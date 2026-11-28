import { createClient } from "https://esm.sh/@supabase/supabase-js@2";

const corsHeaders = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Headers": "authorization, x-client-info, apikey, content-type",
  "Access-Control-Allow-Methods": "POST, OPTIONS",
};

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), {
  status,
  headers: { ...corsHeaders, "Content-Type": "application/json" },
});

Deno.serve(async (request: Request) => {
  if (request.method === "OPTIONS") return new Response("ok", { headers: corsHeaders });
  if (request.method !== "POST") return json({ message: "Méthode non autorisée." }, 405);

  const projectUrl = Deno.env.get("SUPABASE_URL");
  // Current Supabase projects expose named key maps; keep legacy fallbacks for older projects.
  const publishableKey = Deno.env.get("PRESSING_SUPABASE_PUBLISHABLE_KEY")
    ?? readDefaultKey("SUPABASE_PUBLISHABLE_KEYS")
    ?? Deno.env.get("SUPABASE_ANON_KEY");
  const secretKey = Deno.env.get("PRESSING_SUPABASE_SECRET_KEY")
    ?? readDefaultKey("SUPABASE_SECRET_KEYS")
    ?? Deno.env.get("SUPABASE_SERVICE_ROLE_KEY");
  const authorization = request.headers.get("Authorization");
  const accessToken = authorization?.replace(/^Bearer\s+/i, "").trim();

  if (!projectUrl || !publishableKey || !secretKey) {
    const missing = [
      !projectUrl && "SUPABASE_URL",
      !publishableKey && "SUPABASE_PUBLISHABLE_KEYS (ou SUPABASE_ANON_KEY)",
      !secretKey && "SUPABASE_SECRET_KEYS (ou PRESSING_SUPABASE_SECRET_KEY)",
    ].filter(Boolean);
    console.error("Configuration manquante pour admin-create-account:", missing);
    return json({ message: `Configuration Supabase manquante : ${missing.join(", ")}. Redéploie la fonction après correction.` }, 503);
  }
  if (!accessToken) return json({ message: "Session absente. Reconnecte-toi." }, 401);

  try {
    // Vérifie la session auprès d'Auth, puis lit le profil avec les droits RLS de l'appelant.
    const caller = createClient(projectUrl, publishableKey, {
      global: { headers: { Authorization: `Bearer ${accessToken}` } },
      auth: { persistSession: false, autoRefreshToken: false },
    });
    const { data: authData, error: authError } = await caller.auth.getUser(accessToken);
    if (authError || !authData.user) return json({ message: "Session invalide ou expirée. Reconnecte-toi." }, 401);

    const { data: profile, error: profileError } = await caller
      .from("app_users")
      .select("role,is_active")
      .eq("id", authData.user.id)
      .maybeSingle();
    if (profileError) {
      console.error("Lecture du profil administrateur échouée:", profileError.message);
      return json({ message: "Impossible de vérifier les droits de ce compte." }, 403);
    }
    if (!profile?.is_active || profile.role !== "admin") {
      return json({ message: "Seul un administrateur actif peut gérer les comptes." }, 403);
    }

    const body = await request.json();
    const action = body?.action;
    const email = typeof body?.email === "string" ? body.email.trim().toLowerCase() : "";

    // This privileged key is read only from Supabase Function secrets, never from the desktop.
    if (action === "list_employees") {
      const { response, body: employees } = await adminRequest(
        projectUrl, secretKey,
        "/rest/v1/app_users?select=id,email,full_name,role,is_active,created_at&role=eq.employee&order=created_at.desc",
        "GET",
      );
      if (!response.ok) return dbFailure(readRemoteMessage(employees, "Erreur base de données"), "La liste des employés n’a pas pu être chargée.");
      return json(employees ?? []);
    }

    if (action === "create_employee") {
      const fullName = typeof body?.fullName === "string" ? body.fullName.trim() : "";
      const temporaryPassword = typeof body?.temporaryPassword === "string" ? body.temporaryPassword : "";
      if (!isValidEmail(email)) return json({ message: "Saisis une adresse e-mail valide." }, 400);
      if (!fullName || temporaryPassword.length < 8) {
        return json({ message: "Nom, e-mail et mot de passe temporaire (8 caractères minimum) requis." }, 400);
      }

      const { response: createResponse, body: createBody } = await adminRequest(
        projectUrl, secretKey, "/auth/v1/admin/users", "POST", {
        email,
        password: temporaryPassword,
        email_confirm: true,
        user_metadata: { full_name: fullName },
      });
      const newUserId = createBody?.id;
      if (!createResponse.ok || typeof newUserId !== "string") {
        return authFailure(readRemoteMessage(createBody, "La création du compte Auth a échoué."));
      }

      const { response: insertResponse, body: insertBody } = await adminRequest(
        projectUrl, secretKey, "/rest/v1/app_users", "POST", {
        id: newUserId,
        email,
        full_name: fullName,
        role: "employee",
        is_active: true,
      });
      if (!insertResponse.ok) {
        await deleteAuthUser(projectUrl, secretKey, newUserId);
        return dbFailure(readRemoteMessage(insertBody, "Erreur base de données"), "Le profil du compte n’a pas pu être enregistré.");
      }

      return json({ id: newUserId, email }, 201);
    }

    if (action === "update_employee") {
      const employeeId = typeof body?.employeeId === "string" ? body.employeeId : "";
      const fullName = typeof body?.fullName === "string" ? body.fullName.trim() : "";
      const isActive = typeof body?.isActive === "boolean" ? body.isActive : null;
      if (!isUuid(employeeId)) return json({ message: "Identifiant employé invalide." }, 400);
      if (!isValidEmail(email) || !fullName || isActive === null) {
        return json({ message: "Nom, e-mail et état du compte sont requis." }, 400);
      }

      const { response: lookupResponse, body: matches } = await adminRequest(
        projectUrl, secretKey,
        `/rest/v1/app_users?select=id,email,full_name,role,is_active&id=eq.${employeeId}&role=eq.employee`,
        "GET",
      );
      if (!lookupResponse.ok) return dbFailure(readRemoteMessage(matches, "Erreur base de données"), "Le compte employé n’a pas pu être vérifié.");
      const employee = Array.isArray(matches) ? matches[0] : null;
      if (!employee) return json({ message: "Cet employé n’existe plus ou son rôle n’est pas employé." }, 404);

      const { response: authResponse, body: authBody } = await adminRequest(
        projectUrl, secretKey, `/auth/v1/admin/users/${employeeId}`, "PUT", {
          email,
          email_confirm: true,
          user_metadata: { full_name: fullName },
        },
      );
      if (!authResponse.ok) return authFailure(readRemoteMessage(authBody, "La mise à jour du compte Auth a échoué."));

      const { response: profileResponse, body: profileBody } = await adminRequest(
        projectUrl, secretKey,
        `/rest/v1/app_users?id=eq.${employeeId}&role=eq.employee`,
        "PATCH", { email, full_name: fullName, is_active: isActive },
      );
      if (!profileResponse.ok) {
        await adminRequest(projectUrl, secretKey, `/auth/v1/admin/users/${employeeId}`, "PUT", {
          email: employee.email,
          email_confirm: true,
          user_metadata: { full_name: employee.full_name },
        });
        return dbFailure(readRemoteMessage(profileBody, "Erreur base de données"), "Le profil employé n’a pas pu être mis à jour.");
      }
      return json({ message: "Le compte employé a été mis à jour." });
    }

    if (action === "delete_employee") {
      const employeeId = typeof body?.employeeId === "string" ? body.employeeId : "";
      if (!isUuid(employeeId)) return json({ message: "Identifiant employé invalide." }, 400);
      if (employeeId === authData.user.id) return json({ message: "Tu ne peux pas supprimer le compte actuellement connecté." }, 400);

      const { response: lookupResponse, body: matches } = await adminRequest(
        projectUrl, secretKey,
        `/rest/v1/app_users?select=id,role&id=eq.${employeeId}&role=eq.employee`,
        "GET",
      );
      if (!lookupResponse.ok) return dbFailure(readRemoteMessage(matches, "Erreur base de données"), "Le compte employé n’a pas pu être vérifié.");
      if (!Array.isArray(matches) || matches.length === 0) {
        return json({ message: "Cet employé n’existe plus ou son rôle n’est pas employé." }, 404);
      }

      const { response: deleteResponse, body: deleteBody } = await adminRequest(
        projectUrl, secretKey, `/auth/v1/admin/users/${employeeId}`, "DELETE");
      if (!deleteResponse.ok) return dbFailure(readRemoteMessage(deleteBody, "Erreur Auth"), "Le compte employé n’a pas pu être supprimé.");
      return json({ message: "Le compte employé a été supprimé. Son historique opérationnel est conservé." });
    }

    if (action === "create_client_portal_account") {
      if (!isValidEmail(email)) return json({ message: "Saisis une adresse e-mail valide." }, 400);
      const clientId = typeof body?.clientId === "string" ? body.clientId : "";
      if (!isUuid(clientId)) {
        return json({ message: "Fiche client invalide." }, 400);
      }

      const { response: clientResponse, body: clients } = await adminRequest(
        projectUrl, secretKey, `/rest/v1/clients?select=id&id=eq.${clientId}`, "GET");
      if (!clientResponse.ok) return dbFailure(readRemoteMessage(clients, "Erreur base de données"), "La fiche client n’a pas pu être vérifiée.");
      const client = Array.isArray(clients) ? clients[0] : null;
      if (!client) return json({ message: "Cette fiche client n’existe plus." }, 404);

      const { response: lookupResponse, body: links } = await adminRequest(
        projectUrl, secretKey, `/rest/v1/client_accounts?select=user_id&client_id=eq.${clientId}`, "GET");
      if (!lookupResponse.ok) return dbFailure(readRemoteMessage(links, "Erreur base de données"), "Le compte client n’a pas pu être vérifié.");
      const linked = Array.isArray(links) ? links[0] : null;
      if (linked) return json({ message: "Un compte portail est déjà lié à cette fiche client." }, 409);

      const temporaryPassword = `${randomHex(10)}aA!7`;
      const { response: createResponse, body: createBody } = await adminRequest(
        projectUrl, secretKey, "/auth/v1/admin/users", "POST", {
        email,
        password: temporaryPassword,
        email_confirm: true,
        user_metadata: { account_type: "customer" },
      });
      const newUserId = createBody?.id;
      if (!createResponse.ok || typeof newUserId !== "string") {
        return authFailure(readRemoteMessage(createBody, "La création du compte client a échoué."));
      }

      const { response: linkResponse, body: linkBody } = await adminRequest(
        projectUrl, secretKey, "/rest/v1/client_accounts", "POST", {
        user_id: newUserId,
        client_id: clientId,
      });
      if (!linkResponse.ok) {
        await deleteAuthUser(projectUrl, secretKey, newUserId);
        return dbFailure(readRemoteMessage(linkBody, "Erreur base de données"), "L’association à la fiche client a échoué.");
      }

      return json({ email, temporaryPassword }, 201);
    }

    return json({ message: "Action inconnue." }, 400);
  } catch (error) {
    console.error("Erreur inattendue dans admin-create-account:", error);
    return json({ message: "Erreur interne lors de la création du compte." }, 500);
  }
});

function authFailure(message: string) {
  if (/already|exists|registered|duplicate/i.test(message)) {
    return json({ message: "Cette adresse e-mail possède déjà un compte Supabase Auth." }, 409);
  }
  console.error("Échec Auth Supabase:", message);
  return json({ message: "La création du compte Auth a échoué. Vérifie l’adresse e-mail et les paramètres Auth." }, 400);
}

function isValidEmail(email: string) {
  return /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email);
}

function isUuid(value: string) {
  return /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i.test(value);
}

function dbFailure(details: string, message: string) {
  console.error(message, details);
  return json({ message }, 400);
}

function randomHex(byteCount: number) {
  const bytes = crypto.getRandomValues(new Uint8Array(byteCount));
  return Array.from(bytes, (value) => value.toString(16).padStart(2, "0")).join("");
}

async function adminRequest(
  projectUrl: string,
  secretKey: string,
  path: string,
  method: string,
  payload?: unknown,
) {
  const headers = new Headers({ apikey: secretKey, Accept: "application/json" });
  // Legacy service_role keys are JWTs; sb_secret keys are sent in apikey only.
  if (secretKey.startsWith("eyJ")) headers.set("Authorization", `Bearer ${secretKey}`);
  if (payload !== undefined) headers.set("Content-Type", "application/json");
  const response = await fetch(`${projectUrl}${path}`, {
    method,
    headers,
    body: payload === undefined ? undefined : JSON.stringify(payload),
  });
  const text = await response.text();
  let body: any = null;
  try { body = text ? JSON.parse(text) : null; } catch { body = { message: text }; }
  return { response, body };
}

async function deleteAuthUser(projectUrl: string, secretKey: string, userId: string) {
  const { response } = await adminRequest(projectUrl, secretKey, `/auth/v1/admin/users/${userId}`, "DELETE");
  if (!response.ok) console.error("Le nettoyage du compte Auth incomplet a échoué:", response.status);
}

function readRemoteMessage(body: any, fallback: string): string {
  for (const property of ["msg", "message", "error_description", "error"]) {
    if (typeof body?.[property] === "string" && body[property].trim()) return body[property];
  }
  return fallback;
}

function readDefaultKey(variableName: string): string | undefined {
  const raw = Deno.env.get(variableName);
  if (!raw) return undefined;
  try {
    const keys = JSON.parse(raw);
    const defaultKey = keys?.default;
    return typeof defaultKey === "string" && defaultKey ? defaultKey : undefined;
  } catch (error) {
    console.error(`La variable ${variableName} n’est pas un objet JSON valide.`);
    return undefined;
  }
}
