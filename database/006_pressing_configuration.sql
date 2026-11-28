-- Paramètres partagés du pressing (identité et options opérationnelles).
-- À exécuter après les scripts 001 à 005 dans le SQL Editor Supabase.

-- Crée la table si la migration 003 qui la contenait à l'origine n'a pas été appliquée.
create table if not exists public.pressing_settings (
    id smallint primary key default 1 check (id = 1),
    express_surcharge numeric(12,2) not null default 1000 check (express_surcharge >= 0),
    currency_code char(3) not null default 'XAF',
    updated_at timestamptz not null default now(),
    business_name text not null default 'L''Atelier du Lavage',
    business_address text not null default '',
    business_phone text not null default '',
    business_email text not null default '',
    express_enabled boolean not null default true,
    multiple_pickup_dates_enabled boolean not null default true,
    show_tariff_on_home boolean not null default true,
    debt_tracking_enabled boolean not null default true
);

insert into public.pressing_settings (id) values (1) on conflict (id) do nothing;

alter table public.pressing_settings
    add column if not exists business_name text not null default 'L''Atelier du Lavage',
    add column if not exists business_address text not null default '',
    add column if not exists business_phone text not null default '',
    add column if not exists business_email text not null default '',
    add column if not exists express_enabled boolean not null default true,
    add column if not exists multiple_pickup_dates_enabled boolean not null default true,
    add column if not exists show_tariff_on_home boolean not null default true,
    add column if not exists debt_tracking_enabled boolean not null default true;

update public.pressing_settings
set business_name = 'L''Atelier du Lavage'
where id = 1 and (business_name is null or length(trim(business_name)) = 0);

alter table public.pressing_settings enable row level security;
revoke all on public.pressing_settings from anon;
grant select, update on public.pressing_settings to authenticated;
grant all on public.pressing_settings to service_role;

drop policy if exists pressing_settings_staff_read on public.pressing_settings;
create policy pressing_settings_staff_read on public.pressing_settings for select to authenticated
    using ((select public.is_active_app_user()));
drop policy if exists pressing_settings_admin_update on public.pressing_settings;
create policy pressing_settings_admin_update on public.pressing_settings for update to authenticated
    using ((select public.is_app_admin()))
    with check ((select public.is_app_admin()));
