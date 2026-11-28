-- Donnees de recu pour l'application desktop; accessible uniquement au personnel actif.
-- A executer apres database/004_dashboard_functions.sql.

create or replace function public.get_ticket_receipt(p_ticket_id uuid)
returns jsonb
language plpgsql
stable
security definer
set search_path = ''
as $$
declare
    v_ticket_number text;
    v_client_name text;
    v_client_phone text;
    v_created_at timestamptz;
    v_is_express boolean;
    v_items jsonb;
    v_total numeric(12,2);
    v_paid numeric(12,2);
    v_surcharge numeric(12,2) := 0;
begin
    if not public.is_active_app_user() then
        raise exception 'Acces reserve au personnel actif' using errcode = '42501';
    end if;

    select t.ticket_number, c.first_name || ' ' || c.last_name, c.phone_number,
           t.created_at, t.is_express
      into v_ticket_number, v_client_name, v_client_phone, v_created_at, v_is_express
      from public.tickets t
      join public.clients c on c.id = t.client_id
     where t.id = p_ticket_id;
    if not found then raise exception 'Ticket introuvable' using errcode = 'P0002'; end if;

    select coalesce(sum(i.unit_price),0)::numeric(12,2),
           coalesce(jsonb_agg(jsonb_build_object(
               'category', i.category,
               'description', i.description,
               'unitPrice', i.unit_price,
               'depositedAt', i.deposited_at,
               'expectedPickupAt', i.expected_pickup_at,
               'status', i.status
           ) order by i.deposited_at), '[]'::jsonb)
      into v_total, v_items
      from public.ticket_items i where i.ticket_id = p_ticket_id;

    if v_is_express then
        select coalesce(s.express_surcharge,0) into v_surcharge
          from public.pressing_settings s where s.id = 1;
        v_total := v_total + coalesce(v_surcharge,0);
    end if;

    select coalesce(sum(p.amount),0)::numeric(12,2) into v_paid
      from public.payments p where p.ticket_id = p_ticket_id;

    return jsonb_build_object(
        'ticketNumber', v_ticket_number,
        'clientName', v_client_name,
        'clientPhone', v_client_phone,
        'createdAt', v_created_at,
        'isExpress', v_is_express,
        'totalAmount', v_total,
        'paidAmount', v_paid,
        'balance', greatest(v_total - v_paid,0),
        'items', v_items
    );
end;
$$;

revoke all on function public.get_ticket_receipt(uuid) from public, anon;
grant execute on function public.get_ticket_receipt(uuid) to authenticated;
