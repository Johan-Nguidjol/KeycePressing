CREATE DATABASE IF NOT EXISTS pressing_lan CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;
CREATE USER IF NOT EXISTS 'pressing_app'@'localhost' IDENTIFIED BY 'CHANGE_THIS_PASSWORD';
GRANT SELECT, INSERT, UPDATE, DELETE, CREATE, ALTER, INDEX ON pressing_lan.* TO 'pressing_app'@'localhost';
FLUSH PRIVILEGES;
USE pressing_lan;

CREATE TABLE IF NOT EXISTS installation_state (
  id TINYINT PRIMARY KEY,
  is_configured BOOLEAN NOT NULL DEFAULT FALSE
) ENGINE=InnoDB;
INSERT IGNORE INTO installation_state (id, is_configured) VALUES (1, FALSE);
CREATE TABLE IF NOT EXISTS app_users (
  id CHAR(36) PRIMARY KEY,
  email VARCHAR(190) NOT NULL UNIQUE,
  full_name VARCHAR(160) NOT NULL,
  password_hash VARCHAR(300) NOT NULL,
  role ENUM('admin','employee') NOT NULL DEFAULT 'employee',
  is_active BOOLEAN NOT NULL DEFAULT TRUE,
  created_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS clients (
  id CHAR(36) PRIMARY KEY,
  last_name VARCHAR(100) NOT NULL,
  first_name VARCHAR(100) NOT NULL,
  phone_number VARCHAR(40) NOT NULL,
  whatsapp_number VARCHAR(40) NULL,
  email VARCHAR(190) NULL,
  created_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  INDEX ix_clients_name (last_name, first_name),
  INDEX ix_clients_phone (phone_number)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS pricing_categories (
  id CHAR(36) PRIMARY KEY,
  name VARCHAR(100) NOT NULL UNIQUE,
  price DECIMAL(12,2) NOT NULL DEFAULT 0,
  is_active BOOLEAN NOT NULL DEFAULT TRUE,
  display_order INT NOT NULL DEFAULT 0
) ENGINE=InnoDB;
INSERT IGNORE INTO pricing_categories(id,name,price,is_active,display_order) VALUES
('00000000-0000-4000-8000-000000000001','Chemise',2000,TRUE,1),
('00000000-0000-4000-8000-000000000002','Pantalon',2500,TRUE,2),
('00000000-0000-4000-8000-000000000003','Robe',3000,TRUE,3),
('00000000-0000-4000-8000-000000000004','Costume',5000,TRUE,4),
('00000000-0000-4000-8000-000000000005','Drap (1 pièce)',1500,TRUE,5);

CREATE TABLE IF NOT EXISTS pressing_settings (
  id TINYINT PRIMARY KEY DEFAULT 1,
  business_name VARCHAR(160) NOT NULL DEFAULT 'L’Atelier du Lavage',
  business_address VARCHAR(255) NOT NULL DEFAULT '',
  business_phone VARCHAR(40) NOT NULL DEFAULT '',
  express_surcharge DECIMAL(12,2) NOT NULL DEFAULT 1000,
  currency_code CHAR(4) NOT NULL DEFAULT 'FCFA',
  express_enabled BOOLEAN NOT NULL DEFAULT TRUE,
  multiple_pickup_dates_enabled BOOLEAN NOT NULL DEFAULT TRUE
) ENGINE=InnoDB;
INSERT IGNORE INTO pressing_settings (id) VALUES (1);

CREATE TABLE IF NOT EXISTS tickets (
  id CHAR(36) PRIMARY KEY,
  ticket_number VARCHAR(40) NOT NULL UNIQUE,
  client_id CHAR(36) NOT NULL,
  created_by CHAR(36) NOT NULL,
  created_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  is_express BOOLEAN NOT NULL DEFAULT FALSE,
  express_surcharge DECIMAL(12,2) NOT NULL DEFAULT 1000,
  notes VARCHAR(1000) NOT NULL DEFAULT '',
  CONSTRAINT fk_tickets_client FOREIGN KEY (client_id) REFERENCES clients(id),
  CONSTRAINT fk_tickets_user FOREIGN KEY (created_by) REFERENCES app_users(id),
  INDEX ix_tickets_client_date (client_id, created_at)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS ticket_items (
  id CHAR(36) PRIMARY KEY,
  ticket_id CHAR(36) NOT NULL,
  category VARCHAR(100) NOT NULL,
  description VARCHAR(255) NOT NULL DEFAULT '',
  quantity INT NOT NULL DEFAULT 1,
  photo_path VARCHAR(500) NULL,
  photo_hash CHAR(16) NULL,
  treatments VARCHAR(500) NOT NULL DEFAULT '[]',
  unit_price DECIMAL(12,2) NOT NULL,
  deposited_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  expected_pickup_at DATETIME(6) NOT NULL,
  picked_up_at DATETIME(6) NULL,
  status ENUM('Deposited','InProgress','Ready','PickedUp') NOT NULL DEFAULT 'Deposited',
  CONSTRAINT fk_items_ticket FOREIGN KEY (ticket_id) REFERENCES tickets(id),
  INDEX ix_items_status (status),
  INDEX ix_items_photo_hash (photo_hash)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS payments (
  id CHAR(36) PRIMARY KEY,
  ticket_id CHAR(36) NOT NULL,
  amount DECIMAL(12,2) NOT NULL,
  method ENUM('Cash','MobileMoney','BankTransfer','Other') NOT NULL,
  paid_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  created_by CHAR(36) NOT NULL,
  CONSTRAINT fk_payments_ticket FOREIGN KEY (ticket_id) REFERENCES tickets(id),
  CONSTRAINT fk_payments_user FOREIGN KEY (created_by) REFERENCES app_users(id),
  INDEX ix_payments_date (paid_at)
) ENGINE=InnoDB;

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

CREATE TABLE IF NOT EXISTS operation_history (
  id BIGINT AUTO_INCREMENT PRIMARY KEY,
  ticket_id CHAR(36) NULL,
  item_id CHAR(36) NULL,
  user_id CHAR(36) NOT NULL,
  operation_type VARCHAR(40) NOT NULL,
  details JSON NULL,
  occurred_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  CONSTRAINT fk_history_user FOREIGN KEY (user_id) REFERENCES app_users(id),
  CONSTRAINT fk_history_ticket FOREIGN KEY (ticket_id) REFERENCES tickets(id),
  CONSTRAINT fk_history_item FOREIGN KEY (item_id) REFERENCES ticket_items(id),
  INDEX ix_history_date (occurred_at)
) ENGINE=InnoDB;



