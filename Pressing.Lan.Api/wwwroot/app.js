let catalog = {
  businessName: "Keyce Pressing",
  currencyCode: "FCFA",
  expressSurcharge: 1000,
  expressEnabled: true,
  treatments: ["Lavage", "Repassage"],
  tariffs: []
};

const cart = [];
let lastTrackQuery = null;
let autoRefreshTimer = null;

const $ = (id) => document.getElementById(id);

function formatMoney(val) {
  return Number(val || 0).toLocaleString("fr-FR") + " " + (catalog.currencyCode || "FCFA");
}

function escapeHtml(text) {
  const div = document.createElement("div");
  div.textContent = text ?? "";
  return div.innerHTML;
}

function initTabs() {
  document.querySelectorAll(".tab-btn").forEach((btn) => {
    btn.addEventListener("click", () => switchTab(btn.dataset.tab));
  });
}

function switchTab(tabName) {
  document.querySelectorAll(".tab-btn").forEach((b) => b.classList.toggle("active", b.dataset.tab === tabName));
  document.querySelectorAll(".tab-panel").forEach((p) => p.classList.toggle("active", p.id === `tab-${tabName}`));
}

function setDefaultPickupDate() {
  const dt = new Date(Date.now() + 2 * 60 * 60 * 1000);
  dt.setMinutes(0, 0, 0);
  const pad = (n) => String(n).padStart(2, "0");
  const local = `${dt.getFullYear()}-${pad(dt.getMonth() + 1)}-${pad(dt.getDate())}T${pad(dt.getHours())}:${pad(dt.getMinutes())}`;
  $("preferred-pickup").value = local;
}

async function loadCatalog() {
  try {
    const res = await fetch("/api/public/catalog");
    if (!res.ok) return;
    catalog = await res.json();

    $("business-name").textContent = catalog.businessName || "Keyce Pressing";
    const metaParts = [catalog.businessAddress, catalog.businessPhone].filter(Boolean);
    if (metaParts.length) $("business-meta").textContent = metaParts.join(" · ");

    const select = $("item-category");
    select.innerHTML = "";
    catalog.tariffs.forEach((t) => {
      const opt = document.createElement("option");
      opt.value = t.name;
      opt.dataset.price = t.price;
      opt.textContent = `${t.name} (${formatMoney(t.price)})`;
      select.appendChild(opt);
    });

    const treatmentsBox = $("treatments-list");
    treatmentsBox.innerHTML = "";
    const defaults = new Set(["Lavage", "Repassage"]);
    catalog.treatments.forEach((tr) => {
      const label = document.createElement("label");
      label.className = "chip";
      const cb = document.createElement("input");
      cb.type = "checkbox";
      cb.value = tr;
      cb.checked = defaults.has(tr);
      label.appendChild(cb);
      label.append(" " + tr);
      treatmentsBox.appendChild(label);
    });

    const expressCheck = $("is-express");
    expressCheck.disabled = !catalog.expressEnabled;
    $("express-surcharge-label").textContent = catalog.expressEnabled
      ? `(+ ${formatMoney(catalog.expressSurcharge)})`
      : "(indisponible)";

    renderCart();
  } catch (err) {
    console.error("Catalogue indisponible:", err);
  }
}

function renderCart() {
  const list = $("cart-list");
  const empty = $("cart-empty");
  list.innerHTML = "";

  if (cart.length === 0) {
    empty.classList.remove("hidden");
  } else {
    empty.classList.add("hidden");
    cart.forEach((item, index) => {
      const li = document.createElement("li");
      li.className = "cart-item";
      li.innerHTML = `
        <div>
          <strong>${item.quantity} × ${escapeHtml(item.category)}</strong>
          ${item.description ? ` — ${escapeHtml(item.description)}` : ""}
          <small>${escapeHtml(item.treatments.join(", "))} · ${formatMoney(item.unitPrice * item.quantity)}</small>
        </div>
        <button type="button" title="Retirer" data-idx="${index}">✕</button>
      `;
      li.querySelector("button").addEventListener("click", () => {
        cart.splice(index, 1);
        renderCart();
      });
      list.appendChild(li);
    });
  }

  const itemsTotal = cart.reduce((sum, x) => sum + x.unitPrice * x.quantity, 0);
  const surcharge = cart.length > 0 && $("is-express").checked ? Number(catalog.expressSurcharge || 0) : 0;
  $("estimated-total").textContent = formatMoney(itemsTotal + surcharge);
}

function addItemToCart() {
  const select = $("item-category");
  const opt = select.selectedOptions[0];
  if (!opt) return;

  const category = opt.value;
  const unitPrice = Number(opt.dataset.price || 0);
  const quantity = Math.max(1, Math.min(100, parseInt($("item-qty").value || "1", 10)));
  const description = $("item-desc").value.trim();
  const treatments = Array.from(document.querySelectorAll("#treatments-list input:checked")).map((c) => c.value);
  if (treatments.length === 0) {
    showOrderError("Sélectionne au moins une opération (ex. Lavage).");
    return;
  }

  hideOrderError();
  cart.push({ category, description, quantity, unitPrice, treatments });
  $("item-qty").value = "1";
  $("item-desc").value = "";
  renderCart();
}

function showOrderError(msg) {
  const box = $("order-error");
  box.textContent = msg;
  box.classList.remove("hidden");
}
function hideOrderError() {
  $("order-error").classList.add("hidden");
}

async function submitPickupOrder(e) {
  e.preventDefault();
  hideOrderError();

  if (cart.length === 0) {
    showOrderError("Ajoute au moins un article à récupérer.");
    return;
  }

  const payload = {
    customerName: $("customer-name").value.trim(),
    phoneNumber: $("phone-number").value.trim(),
    whatsappNumber: $("whatsapp-number").value.trim() || null,
    email: $("email").value.trim() || null,
    pickupAddress: $("pickup-address").value.trim(),
    preferredPickupAt: $("preferred-pickup").value,
    isExpress: $("is-express").checked,
    items: cart.map((x) => ({
      category: x.category,
      description: x.description,
      quantity: x.quantity,
      treatments: x.treatments
    })),
    notes: $("notes").value.trim() || null
  };

  const btn = $("submit-order-btn");
  btn.disabled = true;
  btn.textContent = "Envoi en cours…";

  try {
    const res = await fetch("/api/public/pickup-requests", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload)
    });
    const data = await res.json();
    if (!res.ok) {
      showOrderError(data.message || "Impossible d'enregistrer la commande.");
      return;
    }

    $("confirm-code").textContent = data.requestCode;
    $("confirm-total").textContent = formatMoney(data.estimatedTotal);
    $("order-confirmation").classList.remove("hidden");

    // Pré-remplit l'onglet suivi pour un clic direct
    $("track-code").value = data.requestCode;
    $("track-phone").value = payload.phoneNumber;

    cart.length = 0;
    renderCart();
    $("pickup-form").classList.add("hidden");
  } catch (err) {
    showOrderError("Erreur de connexion au serveur.");
  } finally {
    btn.disabled = false;
    btn.textContent = "Valider la demande de ramassage";
  }
}

async function fetchTracking(code, phone) {
  const errBox = $("track-error");
  errBox.classList.add("hidden");

  try {
    const url = `/api/public/track?code=${encodeURIComponent(code)}&phone=${encodeURIComponent(phone)}`;
    const res = await fetch(url);
    const data = await res.json();
    if (!res.ok) {
      $("track-result").classList.add("hidden");
      errBox.textContent = data.message || "Commande introuvable.";
      errBox.classList.remove("hidden");
      return;
    }

    lastTrackQuery = { code, phone };
    renderTracking(data);
  } catch (err) {
    errBox.textContent = "Impossible de joindre le serveur.";
    errBox.classList.remove("hidden");
  }
}

function renderTracking(data) {
  $("track-result").classList.remove("hidden");
  $("track-display-code").textContent = data.ticketNumber
    ? `${data.trackingCode}${data.ticketNumber !== data.trackingCode ? " → " + data.ticketNumber : ""}`
    : data.trackingCode;
  $("track-client-name").textContent = data.customerName;
  $("track-source-label").textContent = data.sourceType.includes("pickup") ? "COMMANDE WEB & RAMASSAGE" : "TICKET PRESSING";

  const created = new Date(data.createdAt).toLocaleString("fr-FR");
  $("track-meta").textContent = `Créée le ${created}${data.isExpress ? " · Express" : ""}`;

  const pill = $("track-status-pill");
  pill.textContent = data.overallLabel;
  pill.className = "status-pill" + (data.isReadyForPickup ? " ready" : data.overallStage === 0 ? " cancelled" : "");

  const readyBanner = $("ready-alert-banner");
  if (data.isReadyForPickup) {
    readyBanner.classList.remove("hidden");
    const addr = data.businessAddress ? ` Adresse de retrait : ${data.businessAddress}.` : "";
    const due = data.balanceAmount > 0
      ? ` Solde à régler : ${formatMoney(data.balanceAmount)}.`
      : " Commande déjà réglée.";
    $("ready-banner-text").textContent = "Vos vêtements sont propres et disponibles." + due + addr;
  } else {
    readyBanner.classList.add("hidden");
  }

  document.querySelectorAll("#track-timeline .step").forEach((step) => {
    const num = parseInt(step.dataset.step, 10);
    step.classList.remove("done", "current");
    if (data.overallStage > 0) {
      if (num < data.overallStage) step.classList.add("done");
      else if (num === data.overallStage) step.classList.add("current");
    }
  });

  const pickupBox = $("pickup-info-box");
  if (data.pickupAddress) {
    pickupBox.classList.remove("hidden");
    const passDate = data.preferredPickupAt ? new Date(data.preferredPickupAt).toLocaleString("fr-FR") : "—";
    const courier = data.assignedCourier ? ` · Livreur assigné : <strong>${escapeHtml(data.assignedCourier)}</strong>` : "";
    pickupBox.innerHTML = `📍 Ramassage à : <strong>${escapeHtml(data.pickupAddress)}</strong> · Créneau : ${escapeHtml(passDate)}${courier}`;
  } else {
    pickupBox.classList.add("hidden");
  }

  const tbody = $("track-items-body");
  tbody.innerHTML = "";
  data.items.forEach((item) => {
    const tr = document.createElement("tr");
    const pickupDate = item.expectedPickupAt ? new Date(item.expectedPickupAt).toLocaleDateString("fr-FR") : "À confirmer";
    tr.innerHTML = `
      <td><strong>${escapeHtml(item.category)}</strong>${item.description ? `<br><small>${escapeHtml(item.description)}</small>` : ""}</td>
      <td>${item.quantity}</td>
      <td>${escapeHtml((item.treatments || []).join(", "))}</td>
      <td>${escapeHtml(pickupDate)}</td>
      <td>${escapeHtml(item.statusLabel)}</td>
      <td>${formatMoney(item.unitPrice * item.quantity)}</td>
    `;
    tbody.appendChild(tr);
  });

  $("track-total").textContent = formatMoney(data.totalAmount);
  $("track-paid").textContent = formatMoney(data.paidAmount);
  $("track-balance").textContent = formatMoney(data.balanceAmount);
}

document.addEventListener("DOMContentLoaded", () => {
  initTabs();
  setDefaultPickupDate();
  loadCatalog();

  $("add-item-btn").addEventListener("click", addItemToCart);
  $("is-express").addEventListener("change", renderCart);
  $("pickup-form").addEventListener("submit", submitPickupOrder);

  $("go-track-btn").addEventListener("click", () => {
    switchTab("track");
    fetchTracking($("track-code").value.trim(), $("track-phone").value.trim());
  });
  $("new-order-btn").addEventListener("click", () => {
    $("order-confirmation").classList.add("hidden");
    $("pickup-form").classList.remove("hidden");
    setDefaultPickupDate();
  });

  $("track-form").addEventListener("submit", (e) => {
    e.preventDefault();
    fetchTracking($("track-code").value.trim(), $("track-phone").value.trim());
  });
  $("refresh-track-btn").addEventListener("click", () => {
    if (lastTrackQuery) fetchTracking(lastTrackQuery.code, lastTrackQuery.phone);
  });

  // Lecture éventuelle des paramètres URL (?code=WEB-...&phone=...)
  const params = new URLSearchParams(window.location.search);
  const urlCode = params.get("code");
  const urlPhone = params.get("phone");
  if (urlCode) {
    switchTab("track");
    $("track-code").value = urlCode;
    if (urlPhone) {
      $("track-phone").value = urlPhone;
      fetchTracking(urlCode, urlPhone);
    }
  }

  autoRefreshTimer = setInterval(() => {
    if (lastTrackQuery && $("tab-track").classList.contains("active")) {
      fetchTracking(lastTrackQuery.code, lastTrackQuery.phone);
    }
  }, 15000);
});
