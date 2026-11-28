-- Profils applicatifs liés aux comptes gérés par Supabase Auth.
-- Ce script ne crée pas le premier administrateur : voir les étapes dans README.md.

create table if not exists public.app_users (
    id uuid primary key references auth.users(id) on delete cascade,
    email text not null unique,
    full_name text not null,
    role text not null check (role in ('admin', 'employee')),
    is_active boolean not null default true,
    created_at timestamptz not null default now()
);

create index if not exists ix_app_users_role_active on public.app_users (role, is_active);

alter table public.app_users enable row level security;

-- Les employés peuvent consulter leur propre profil pour déterminer l'interface.
-- Aucune opération de création/modification de compte n'est accordée au client.
revoke all on public.app_users from anon, authenticated;
grant select on public.app_users to authenticated;
grant all on public.app_users to service_role;

drop policy if exists app_users_read_own_profile on public.app_users;
create policy app_users_read_own_profile
    on public.app_users for select to authenticated
    using (id = (select auth.uid()));

create or replace function public.is_active_app_user()
returns boolean
language sql
stable
security definer
set search_path = ''
as $$
    select exists (
        select 1
        from public.app_users u
        where u.id = (select auth.uid())
          and u.is_active = true
    );
$$;

create or replace function public.is_app_admin()
returns boolean
language sql
stable
security definer
set search_path = ''
as $$
    select exists (
        select 1
        from public.app_users u
        where u.id = (select auth.uid())
          and u.is_active = true
          and u.role = 'admin'
    );
$$;

revoke all on function public.is_active_app_user() from public, anon;
revoke all on function public.is_app_admin() from public, anon;
grant execute on function public.is_active_app_user() to authenticated, service_role;
grant execute on function public.is_app_admin() to authenticated, service_role;

-- Personnel actif : gestion opérationnelle des clients, tickets et articles.
revoke all on public.clients, public.tickets, public.ticket_items from anon;
grant select, insert, update, delete on public.clients, public.tickets, public.ticket_items to authenticated;
grant all on public.clients, public.tickets, public.ticket_items to service_role;

drop policy if exists clients_active_staff_access on public.clients;
create policy clients_active_staff_access on public.clients for all to authenticated
    using ((select public.is_active_app_user()))
    with check ((select public.is_active_app_user()));

drop policy if exists tickets_active_staff_access on public.tickets;
create policy tickets_active_staff_access on public.tickets for all to authenticated
    using ((select public.is_active_app_user()))
    with check ((select public.is_active_app_user()));

drop policy if exists ticket_items_active_staff_access on public.ticket_items;
create policy ticket_items_active_staff_access on public.ticket_items for all to authenticated
    using ((select public.is_active_app_user()))
    with check ((select public.is_active_app_user()));

-- Les employés peuvent enregistrer un paiement au comptoir, mais seul l'administrateur
-- peut lire les écritures comptables, corriger ou supprimer un paiement.
revoke all on public.payments from anon;
grant insert on public.payments to authenticated;
grant select, insert, update, delete on public.payments to service_role;

drop policy if exists payments_active_staff_insert on public.payments;
create policy payments_active_staff_insert on public.payments for insert to authenticated
    with check ((select public.is_active_app_user()));

drop policy if exists payments_admin_read on public.payments;
create policy payments_admin_read on public.payments for select to authenticated
    using ((select public.is_app_admin()));

drop policy if exists payments_admin_update on public.payments;
create policy payments_admin_update on public.payments for update to authenticated
    using ((select public.is_app_admin()))
    with check ((select public.is_app_admin()));

drop policy if exists payments_admin_delete on public.payments;
create policy payments_admin_delete on public.payments for delete to authenticated
    using ((select public.is_app_admin()));

-- Après avoir créé le compte initial dans Supabase Auth, décommenter et adapter :
-- insert into public.app_users (id, email, full_name, role, is_active)
-- select id, email, 'Nom de l’administrateur', 'admin', true
-- from auth.users where email = 'admin@votre-pressing.cm'
-- on conflict (id) do update set role = 'admin', is_active = true;
