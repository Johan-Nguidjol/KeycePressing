-- Schéma initial pour Supabase PostgreSQL.
-- Les accès directs depuis les postes clients seront interdits : l'API C# contrôlera les droits.

create extension if not exists pgcrypto;

create table if not exists public.clients (
    id uuid primary key default gen_random_uuid(),
    last_name text not null,
    first_name text not null,
    phone_number text not null,
    whatsapp_number text,
    created_at timestamptz not null default now(),
    constraint clients_phone_not_blank check (length(trim(phone_number)) > 0)
);

create index if not exists ix_clients_name on public.clients (last_name, first_name);
create index if not exists ix_clients_phone on public.clients (phone_number);

create table if not exists public.tickets (
    id uuid primary key default gen_random_uuid(),
    ticket_number text not null unique,
    client_id uuid not null references public.clients(id),
    created_at timestamptz not null default now(),
    is_express boolean not null default false
);

create index if not exists ix_tickets_client_created on public.tickets (client_id, created_at desc);

create table if not exists public.ticket_items (
    id uuid primary key default gen_random_uuid(),
    ticket_id uuid not null references public.tickets(id) on delete cascade,
    category text not null,
    description text not null default '',
    unit_price numeric(12, 2) not null check (unit_price >= 0),
    deposited_at timestamptz not null default now(),
    expected_pickup_at timestamptz not null,
    status text not null default 'Deposited'
        check (status in ('Deposited', 'InProgress', 'Ready', 'PickedUp'))
);

create index if not exists ix_ticket_items_ticket on public.ticket_items (ticket_id);
create index if not exists ix_ticket_items_status_pickup on public.ticket_items (status, expected_pickup_at);

create table if not exists public.payments (
    id uuid primary key default gen_random_uuid(),
    ticket_id uuid not null references public.tickets(id),
    amount numeric(12, 2) not null check (amount > 0),
    currency_code char(3) not null default 'XAF',
    paid_at timestamptz not null default now(),
    method text not null check (method in ('Cash', 'MobileMoney', 'BankTransfer', 'Other'))
);

create index if not exists ix_payments_ticket_paid on public.payments (ticket_id, paid_at desc);

-- Les postes clients et le site n'accèdent pas directement aux tables.
-- Aucune policy RLS publique n'est créée ; les comptes anon/authenticated
-- ne reçoivent aucun droit de lecture ou d'écriture par ce script.
alter table public.clients enable row level security;
alter table public.tickets enable row level security;
alter table public.ticket_items enable row level security;
alter table public.payments enable row level security;
