ALTER TABLE tickets
  ADD COLUMN IF NOT EXISTS notes VARCHAR(1000) NOT NULL DEFAULT '';

CREATE TABLE IF NOT EXISTS cash_expenses (
  id CHAR(36) PRIMARY KEY,
  category VARCHAR(100) NOT NULL,
  description VARCHAR(500) NOT NULL DEFAULT '',
  amount DECIMAL(12,2) NOT NULL,
  spent_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  created_by CHAR(36) NOT NULL,
  CONSTRAINT fk_expenses_user FOREIGN KEY (created_by) REFERENCES app_users(id),
  INDEX ix_expenses_date (spent_at)
) ENGINE=InnoDB;
