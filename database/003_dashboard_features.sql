-- Fonctions de l'accueil et du portail client.
-- A executer apres 001_initial_schema.sql et 002_app_users_and_roles.sql.
-- Ce script est additif et peut etre relance sans recreer les objets existants.

create extension if not exists pgcrypto;
create extension if not exists pg_trgm;

-- Recherche rapide par nom, telephone ou numero de ticket.
create index if not exists ix_clients_name_search on public.clients using gin
    ((coalesce(first_name, '') || ' ' || coalesce(last_name, '')) gin_trgm_ops);
create index if not exists ix_clients_phone_search on public.clients using gin
    (phone_number gin_trgm_ops);
create index if not exists ix_tickets_number_search on public.tickets using gin
    (ticket_number gin_trgm_ops);

-- Catalogue administrable. Le champ ticket_items.category conserve le libelle
-- facture au moment du depot, meme si le tarif change plus tard.
create table if not exists public.pricing_categories (
    id uuid primary key default gen_random_uuid(),
    name text not null unique,
    price numeric(12,2) not null check (price >= 0),
    is_active boolean not null default true,
    display_order integer not null default 0,
    created_at timestamptz not null default now(),
    updated_at timestamptz not null default now(),
    constraint pricing_categories_name_not_blank check (length(trim(name)) > 0)
);

alter table public.pricing_categories enable row level security;
revoke all on public.pricing_categories from anon;
grant select on public.pricing_categories to authenticated;
grant insert, update, delete on public.pricing_categories to authenticated;
grant all on public.pricing_categories to service_role;

drop policy if exists pricing_categories_staff_read on public.pricing_categories;
create policy pricing_categories_staff_read on public.pricing_categories for select to authenticated
    using ((select public.is_active_app_user()));
drop policy if exists pricing_categories_admin_write on public.pricing_categories;
create policy pricing_categories_admin_write on public.pricing_categories for all to authenticated
    using ((select public.is_app_admin()))
    with check ((select public.is_app_admin()));

-- Surcharge configurable pour le traitement express.
create table if not exists public.pressing_settings (
    id smallint primary key default 1 check (id = 1),
    express_surcharge numeric(12,2) not null default 1000 check (express_surcharge >= 0),
    currency_code char(3) not null default 'XAF',
    updated_at timestamptz not null default now()
);
insert into public.pressing_settings (id) values (1) on conflict (id) do nothing;
alter table public.pressing_settings enable row level security;
revoke all on public.pressing_settings from anon;
grant select on public.pressing_settings to authenticated;
grant update on public.pressing_settings to authenticated;
grant all on public.pressing_settings to service_role;
drop policy if exists pressing_settings_staff_read on public.pressing_settings;
create policy pressing_settings_staff_read on public.pressing_settings for select to authenticated
    using ((select public.is_active_app_user()));
drop policy if exists pressing_settings_admin_update on public.pressing_settings;
create policy pressing_settings_admin_update on public.pressing_settings for update to authenticated
    using ((select public.is_app_admin()))
    with check ((select public.is_app_admin()));

-- Informations de retrait independantes pour chaque article.
alter table public.ticket_items add column if not exists picked_up_at timestamptz;
alter table public.ticket_items add column if not exists updated_at timestamptz not null default now();

-- Numerotation sequentielle par jour. Le trigger remplit ticket_number si
-- l'application ne le fournit pas; la contrainte unique deja en place reste active.
create sequence if not exists public.ticket_number_seq;
create or replace function public.assign_ticket_number()
returns trigger
language plpgsql
set search_path = ''
as $$
begin
    if new.ticket_number is null or length(trim(new.ticket_number)) = 0 then
        new.ticket_number := 'TK-' || to_char(clock_timestamp() at time zone 'UTC', 'YYYYMMDD')
            || '-' || lpad(nextval('public.ticket_number_seq'::regclass)::text, 6, '0');
    end if;
    return new;
end;
$$;
drop trigger if exists tickets_assign_number on public.tickets;
create trigger tickets_assign_number before insert on public.tickets
    for each row execute function public.assign_ticket_number();

-- Historique consultable par le personnel actif: depot d'article, changement
-- de statut, retrait et paiement. Les clients ne lisent pas ce journal interne.
create table if not exists public.operation_history (
    id uuid primary key default gen_random_uuid(),
    ticket_id uuid not null references public.tickets(id) on delete cascade,
    ticket_item_id uuid references public.ticket_items(id) on delete set null,
    operation_type text not null check (operation_type in ('Deposit','StatusChanged','Pickup','Payment')),
    amount numeric(12,2),
    details jsonb not null default '{}'::jsonb,
    actor_id uuid references auth.users(id) on delete set null,
    occurred_at timestamptz not null default now()
);
create index if not exists ix_operation_history_date on public.operation_history (occurred_at desc);
create index if not exists ix_operation_history_ticket on public.operation_history (ticket_id, occurred_at desc);
alter table public.operation_history enable row level security;
revoke all on public.operation_history from anon;
grant select on public.operation_history to authenticated;
grant all on public.operation_history to service_role;
drop policy if exists operation_history_staff_read on public.operation_history;
create policy operation_history_staff_read on public.operation_history for select to authenticated
    using ((select public.is_active_app_user()));

create or replace function public.log_ticket_item_operation()
returns trigger
language plpgsql
security definer
set search_path = ''
as $$
begin
    if tg_op = 'INSERT' then
        insert into public.operation_history(ticket_id, ticket_item_id, operation_type, amount, details, actor_id)
        values (new.ticket_id, new.id, 'Deposit', new.unit_price,
                jsonb_build_object('category', new.category, 'description', new.description), auth.uid());
        return new;
    end if;

    if new.status is distinct from old.status then
        insert into public.operation_history(ticket_id, ticket_item_id, operation_type, amount, details, actor_id)
        values (new.ticket_id, new.id,
                case when new.status = 'PickedUp' then 'Pickup' else 'StatusChanged' end,
                null,
                jsonb_build_object('from', old.status, 'to', new.status), auth.uid());
    end if;
    return new;
end;
$$;
drop trigger if exists ticket_items_log_operations on public.ticket_items;
create trigger ticket_items_log_operations after insert or update of status on public.ticket_items
    for each row execute function public.log_ticket_item_operation();

create or replace function public.touch_ticket_item()
returns trigger
language plpgsql
set search_path = ''
as $$
begin
    if new.status is distinct from old.status then
        new.updated_at := now();
        if new.status = 'PickedUp' then
            new.picked_up_at := coalesce(new.picked_up_at, now());
        end if;
    end if;
    return new;
end;
$$;
drop trigger if exists ticket_items_touch on public.ticket_items;
create trigger ticket_items_touch before update of status on public.ticket_items
    for each row execute function public.touch_ticket_item();

create or replace function public.log_payment_operation()
returns trigger
language plpgsql
security definer
set search_path = ''
as $$
begin
    insert into public.operation_history(ticket_id, operation_type, amount, details, actor_id, occurred_at)
    values (new.ticket_id, 'Payment', new.amount,
            jsonb_build_object('method', new.method, 'currency', new.currency_code), auth.uid(), new.paid_at);
    return new;
end;
$$;
drop trigger if exists payments_log_operations on public.payments;
create trigger payments_log_operations after insert on public.payments
    for each row execute function public.log_payment_operation();

-- Association facultative entre un compte Supabase Auth et une fiche client.
-- L'association est creee par l'admin via le service/API, jamais par le client.
create table if not exists public.client_accounts (
    user_id uuid primary key references auth.users(id) on delete cascade,
    client_id uuid not null unique references public.clients(id) on delete cascade,
    created_at timestamptz not null default now()
);
alter table public.client_accounts enable row level security;
revoke all on public.client_accounts from anon, authenticated;
grant select on public.client_accounts to authenticated;
grant all on public.client_accounts to service_role;
drop policy if exists client_accounts_read_own on public.client_accounts;
create policy client_accounts_read_own on public.client_accounts for select to authenticated
    using (user_id = (select auth.uid()));

-- Acces en lecture du portail: un compte client ne voit que sa fiche, ses tickets,
-- ses articles et ses paiements. Les policies personnel existantes restent actives.
grant select on public.clients, public.tickets, public.ticket_items to authenticated;
drop policy if exists clients_customer_read_own on public.clients;
create policy clients_customer_read_own on public.clients for select to authenticated
    using (exists (select 1 from public.client_accounts ca
                   where ca.user_id = (select auth.uid()) and ca.client_id = clients.id));
drop policy if exists tickets_customer_read_own on public.tickets;
create policy tickets_customer_read_own on public.tickets for select to authenticated
    using (exists (select 1 from public.client_accounts ca
                   where ca.user_id = (select auth.uid()) and ca.client_id = tickets.client_id));
drop policy if exists ticket_items_customer_read_own on public.ticket_items;
create policy ticket_items_customer_read_own on public.ticket_items for select to authenticated
    using (exists (select 1 from public.tickets t join public.client_accounts ca on ca.client_id = t.client_id
                   where t.id = ticket_items.ticket_id and ca.user_id = (select auth.uid())));

-- Les paiements sont visibles par l'admin et par le client concerne, pas par les employes.
grant select on public.payments to authenticated;
drop policy if exists payments_customer_read_own on public.payments;
create policy payments_customer_read_own on public.payments for select to authenticated
    using (exists (select 1 from public.tickets t join public.client_accounts ca on ca.client_id = t.client_id
                   where t.id = payments.ticket_id and ca.user_id = (select auth.uid())));

-- Comptes client: ce role ne peut jamais modifier les donnees du pressing.
-- N'attribuez le role client_accounts qu'a des utilisateurs Auth clients, jamais au personnel.

