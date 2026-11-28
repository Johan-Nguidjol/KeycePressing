-- Requetes agregees utilisees par le tableau de bord WPF.
-- A executer apres 003_dashboard_features.sql.

create or replace function public.get_client_balance(p_client_id uuid)
returns table(total_amount numeric, paid_amount numeric, balance numeric)
language plpgsql
stable
security definer
set search_path = ''
as $$
begin
    if not public.is_active_app_user() then
        raise exception 'Acces reserve au personnel actif' using errcode = '42501';
    end if;

    return query
    with ticket_totals as (
        select t.id,
               coalesce(sum(i.unit_price), 0)::numeric(12,2) +
                   case when t.is_express then coalesce((select s.express_surcharge from public.pressing_settings s where s.id = 1), 0) else 0 end as total
        from public.tickets t
        left join public.ticket_items i on i.ticket_id = t.id
        where t.client_id = p_client_id
        group by t.id
    ),
    totals as (
        select coalesce(sum(tt.total), 0)::numeric(12,2) as due,
               coalesce((select sum(p.amount) from public.payments p join public.tickets t on t.id = p.ticket_id
                         where t.client_id = p_client_id), 0)::numeric(12,2) as paid
        from ticket_totals tt
    )
    select totals.due, totals.paid, greatest(totals.due - totals.paid, 0)::numeric(12,2) from totals;
end;
$$;
revoke all on function public.get_client_balance(uuid) from public, anon;
grant execute on function public.get_client_balance(uuid) to authenticated;

create or replace function public.get_admin_dashboard(p_day date default (now() at time zone 'Africa/Douala')::date)
returns jsonb
language plpgsql
stable
security definer
set search_path = ''
as $$
declare
    v_result jsonb;
    v_start timestamptz := (p_day::timestamp at time zone 'Africa/Douala');
    v_end timestamptz := ((p_day + 1)::timestamp at time zone 'Africa/Douala');
begin
    if not public.is_app_admin() then
        raise exception 'Acces reserve a l administrateur' using errcode = '42501';
    end if;

    with ticket_totals as (
        select t.id, t.client_id, t.created_at,
               coalesce(sum(i.unit_price), 0)::numeric(12,2) +
                   case when t.is_express then coalesce(max(s.express_surcharge), 0) else 0 end as due
        from public.tickets t
        left join public.ticket_items i on i.ticket_id = t.id
        left join public.pressing_settings s on s.id = 1
        group by t.id
    ), client_due as (
        select client_id, sum(due)::numeric(12,2) as due, max(created_at) as last_debt_at
        from ticket_totals group by client_id
    ), client_paid as (
        select t.client_id, sum(p.amount)::numeric(12,2) as paid
        from public.tickets t join public.payments p on p.ticket_id = t.id
        group by t.client_id
    ), debt_rows as (
        select c.id, c.first_name, c.last_name,
               greatest(coalesce(d.due,0) - coalesce(p.paid,0), 0)::numeric(12,2) as amount_due,
               d.last_debt_at as last_paid_at
        from public.clients c
        join client_due d on d.client_id = c.id
        left join client_paid p on p.client_id = c.id
        where d.due > coalesce(p.paid,0)
    )
    select jsonb_build_object(
        'clientCount', (select count(*) from public.clients),
        'activeOrderCount', (select count(distinct ticket_id) from public.ticket_items where status <> 'PickedUp'),
        'cashToday', coalesce((select sum(amount) from public.payments where paid_at >= v_start and paid_at < v_end), 0),
        'unpaidCount', (select count(*) from debt_rows),
        'debts', coalesce((select jsonb_agg(jsonb_build_object(
            'clientId', id, 'firstName', first_name, 'lastName', last_name,
               'amountDue', amount_due, 'lastDebtAt', last_paid_at
        ) order by amount_due desc) from debt_rows), '[]'::jsonb)
    ) into v_result;

    return v_result;
end;
$$;
revoke all on function public.get_admin_dashboard(date) from public, anon;
grant execute on function public.get_admin_dashboard(date) to authenticated;

-- Les employes encaissent via cette fonction controlee; ils ne peuvent pas
-- inserer directement une ecriture comptable arbitraire dans payments.
revoke insert on public.payments from authenticated;

create or replace function public.record_ticket_payment(
    p_ticket_id uuid,
    p_amount numeric,
    p_method text
)
returns uuid
language plpgsql
security definer
set search_path = ''
as $$
declare
    v_total numeric(12,2);
    v_paid numeric(12,2);
    v_express boolean;
    v_payment_id uuid;
begin
    if not public.is_active_app_user() then
        raise exception 'Acces reserve au personnel actif' using errcode = '42501';
    end if;
    if p_amount is null or p_amount <= 0 then
        raise exception 'Le montant doit etre superieur a zero' using errcode = '22023';
    end if;
    if p_method not in ('Cash','MobileMoney','BankTransfer','Other') then
        raise exception 'Mode de paiement invalide' using errcode = '22023';
    end if;

    select is_express into v_express from public.tickets where id = p_ticket_id for update;
    if not found then raise exception 'Ticket introuvable' using errcode = 'P0002'; end if;

    select coalesce(sum(i.unit_price),0) +
           case when v_express then coalesce((select s.express_surcharge from public.pressing_settings s where s.id = 1),0) else 0 end
      into v_total from public.ticket_items i where i.ticket_id = p_ticket_id;
    select coalesce(sum(p.amount),0) into v_paid from public.payments p where p.ticket_id = p_ticket_id;
    if p_amount > v_total - v_paid then
        raise exception 'Le paiement depasse le solde restant du ticket' using errcode = '22023';
    end if;

    insert into public.payments(ticket_id, amount, currency_code, method)
    values (p_ticket_id, p_amount, 'XAF', p_method)
    returning id into v_payment_id;
    return v_payment_id;
end;
$$;
revoke all on function public.record_ticket_payment(uuid,numeric,text) from public, anon;
grant execute on function public.record_ticket_payment(uuid,numeric,text) to authenticated;

-- Vue portail: le compte authentifie recupere exclusivement sa propre fiche,
-- ses tickets, les articles, l'historique de statut et ses montants.
create or replace function public.get_customer_dashboard()
returns jsonb
language plpgsql
stable
security definer
set search_path = ''
as $$
declare
    v_client_id uuid;
    v_result jsonb;
begin
    select ca.client_id into v_client_id
    from public.client_accounts ca
    where ca.user_id = (select auth.uid());

    if v_client_id is null then
        raise exception 'Aucune fiche client associee a ce compte' using errcode = '42501';
    end if;

    with ticket_totals as (
        select t.id, t.ticket_number, t.created_at, t.is_express,
               coalesce(sum(i.unit_price),0)::numeric(12,2) +
                 case when t.is_express then coalesce(max(s.express_surcharge),0) else 0 end as total_amount,
               coalesce(jsonb_agg(jsonb_build_object(
                   'category', i.category,
                   'description', i.description,
                   'unitPrice', i.unit_price,
                   'depositedAt', i.deposited_at,
                   'expectedPickupAt', i.expected_pickup_at,
                   'pickedUpAt', i.picked_up_at,
                   'status', i.status
               ) order by i.deposited_at) filter (where i.id is not null), '[]'::jsonb) as items
        from public.tickets t
        left join public.ticket_items i on i.ticket_id = t.id
        left join public.pressing_settings s on s.id = 1
        where t.client_id = v_client_id
        group by t.id
    ), ticket_payments as (
        select p.ticket_id, sum(p.amount)::numeric(12,2) as paid_amount
        from public.payments p
        join public.tickets t on t.id = p.ticket_id
        where t.client_id = v_client_id
        group by p.ticket_id
    ), ticket_rows as (
        select tt.*, coalesce(tp.paid_amount,0)::numeric(12,2) as paid_amount
        from ticket_totals tt left join ticket_payments tp on tp.ticket_id = tt.id
    )
    select jsonb_build_object(
        'client', (select jsonb_build_object('id', c.id, 'firstName', c.first_name,
                    'lastName', c.last_name, 'phoneNumber', c.phone_number)
                   from public.clients c where c.id = v_client_id),
        'totalAmount', coalesce((select sum(total_amount) from ticket_rows),0),
        'paidAmount', coalesce((select sum(paid_amount) from ticket_rows),0),
        'balance', greatest(coalesce((select sum(total_amount - paid_amount) from ticket_rows),0),0),
        'readyCount', coalesce((select count(*) from public.ticket_items i join public.tickets t on t.id=i.ticket_id
                                where t.client_id=v_client_id and i.status='Ready'),0),
        'tickets', coalesce((select jsonb_agg(jsonb_build_object(
            'id',id, 'ticketNumber',ticket_number, 'createdAt',created_at, 'isExpress',is_express,
            'totalAmount',total_amount, 'paidAmount',paid_amount, 'balance',greatest(total_amount-paid_amount,0),
            'items',items
        ) order by created_at desc) from ticket_rows), '[]'::jsonb)
    ) into v_result;

    return v_result;
end;
$$;
revoke all on function public.get_customer_dashboard() from public, anon;
grant execute on function public.get_customer_dashboard() to authenticated;
