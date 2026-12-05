USE pressing_lan;

ALTER TABLE tickets ADD INDEX IF NOT EXISTS ix_tickets_created_at (created_at);
ALTER TABLE ticket_items ADD INDEX IF NOT EXISTS ix_items_pickup_status (expected_pickup_at, status);
ALTER TABLE payments ADD INDEX IF NOT EXISTS ix_payments_paid_at (paid_at);
ALTER TABLE cash_expenses ADD INDEX IF NOT EXISTS ix_expenses_spent_at (spent_at);
ALTER TABLE operation_history ADD INDEX IF NOT EXISTS ix_history_occurred_at (occurred_at);
