-- ============================================================================
-- KEYCE PRESSING (pressing_lan) — Script SQL complet de création de la base
-- Cible : MariaDB / MySQL (XAMPP ou MariaDB Server 10.4+)
--
-- IMPORTANT avant exécution :
-- Remplacez 'CHANGE_THIS_PASSWORD' par votre vrai mot de passe pour pressing_app.
-- ============================================================================

CREATE DATABASE IF NOT EXISTS pressing_lan
  CHARACTER SET utf8mb4
  COLLATE utf8mb4_unicode_ci;

CREATE USER IF NOT EXISTS 'pressing_app'@'localhost' IDENTIFIED BY 'CHANGE_THIS_PASSWORD';
CREATE USER IF NOT EXISTS 'pressing_app'@'127.0.0.1' IDENTIFIED BY 'CHANGE_THIS_PASSWORD';

GRANT SELECT, INSERT, UPDATE, DELETE, CREATE, ALTER, INDEX, LOCK TABLES, SHOW VIEW
  ON pressing_lan.* TO 'pressing_app'@'localhost';
GRANT SELECT, INSERT, UPDATE, DELETE, CREATE, ALTER, INDEX, LOCK TABLES, SHOW VIEW
  ON pressing_lan.* TO 'pressing_app'@'127.0.0.1';
FLUSH PRIVILEGES;

USE pressing_lan;

-- 1. État d'installation
CREATE TABLE IF NOT EXISTS installation_state (
  id TINYINT PRIMARY KEY,
  is_configured BOOLEAN NOT NULL DEFAULT FALSE
) ENGINE=InnoDB;

INSERT IGNORE INTO installation_state (id, is_configured) VALUES (1, FALSE);

-- 2. Utilisateurs du personnel (Administrateur & Employés)
CREATE TABLE IF NOT EXISTS app_users (
  id CHAR(36) PRIMARY KEY,
  email VARCHAR(190) NOT NULL UNIQUE,
  full_name VARCHAR(160) NOT NULL,
  password_hash VARCHAR(300) NOT NULL,
  role ENUM('admin','employee') NOT NULL DEFAULT 'employee',
  is_active BOOLEAN NOT NULL DEFAULT TRUE,
  created_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6)
) ENGINE=InnoDB;

-- 3. Sessions persistantes (jetons hachés SHA-256)
CREATE TABLE IF NOT EXISTS app_sessions (
  token_hash CHAR(64) PRIMARY KEY,
  user_id CHAR(36) NOT NULL,
  expires_at DATETIME(6) NOT NULL,
  created_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  CONSTRAINT fk_sessions_user FOREIGN KEY (user_id) REFERENCES app_users(id) ON DELETE CASCADE,
  INDEX ix_sessions_user (user_id),
  INDEX ix_sessions_expires (expires_at)
) ENGINE=InnoDB;

-- 4. Clients (coordonnées, fidélité et avoir)
CREATE TABLE IF NOT EXISTS clients (
  id CHAR(36) PRIMARY KEY,
  last_name VARCHAR(100) NOT NULL,
  first_name VARCHAR(100) NOT NULL,
  phone_number VARCHAR(40) NOT NULL,
  whatsapp_number VARCHAR(40) NULL,
  email VARCHAR(190) NULL,
  loyalty_points INT NOT NULL DEFAULT 0,
  credit_balance DECIMAL(12,2) NOT NULL DEFAULT 0,
  created_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  INDEX ix_clients_name (last_name, first_name),
  INDEX ix_clients_phone (phone_number)
) ENGINE=InnoDB;

-- 5. Grille tarifaire des prestations
CREATE TABLE IF NOT EXISTS pricing_categories (
  id CHAR(36) PRIMARY KEY,
  name VARCHAR(100) NOT NULL UNIQUE,
  price DECIMAL(12,2) NOT NULL DEFAULT 0,
  is_active BOOLEAN NOT NULL DEFAULT TRUE,
  display_order INT NOT NULL DEFAULT 0
) ENGINE=InnoDB;

INSERT IGNORE INTO pricing_categories (id, name, price, is_active, display_order) VALUES
  ('00000000-0000-4000-8000-000000000001', 'Chemise', 2000, TRUE, 1),
  ('00000000-0000-4000-8000-000000000002', 'Pantalon', 2500, TRUE, 2),
  ('00000000-0000-4000-8000-000000000003', 'Robe', 3000, TRUE, 3),
  ('00000000-0000-4000-8000-000000000004', 'Costume', 5000, TRUE, 4),
  ('00000000-0000-4000-8000-000000000005', 'Drap (1 pièce)', 1500, TRUE, 5);

-- 6. Paramètres généraux du pressing & sauvegarde automatique
CREATE TABLE IF NOT EXISTS pressing_settings (
  id TINYINT PRIMARY KEY DEFAULT 1,
  business_name VARCHAR(160) NOT NULL DEFAULT 'L’Atelier du Lavage',
  business_address VARCHAR(255) NOT NULL DEFAULT '',
  business_phone VARCHAR(40) NOT NULL DEFAULT '',
  express_surcharge DECIMAL(12,2) NOT NULL DEFAULT 1000,
  currency_code CHAR(4) NOT NULL DEFAULT 'FCFA',
  express_enabled BOOLEAN NOT NULL DEFAULT TRUE,
  multiple_pickup_dates_enabled BOOLEAN NOT NULL DEFAULT TRUE,
  auto_backup_enabled BOOLEAN NOT NULL DEFAULT TRUE,
  auto_backup_time CHAR(5) NOT NULL DEFAULT '18:00',
  backup_retention_days INT NOT NULL DEFAULT 30,
  backup_catchup_missed BOOLEAN NOT NULL DEFAULT TRUE,
  last_auto_backup_at DATETIME(6) NULL,
  last_auto_backup_status VARCHAR(255) NULL
) ENGINE=InnoDB;

INSERT IGNORE INTO pressing_settings (id) VALUES (1);

-- 7. Tickets / Commandes
CREATE TABLE IF NOT EXISTS tickets (
  id CHAR(36) PRIMARY KEY,
  ticket_number VARCHAR(40) NOT NULL UNIQUE,
  client_id CHAR(36) NOT NULL,
  created_by CHAR(36) NOT NULL,
  created_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  is_express BOOLEAN NOT NULL DEFAULT FALSE,
  express_surcharge DECIMAL(12,2) NOT NULL DEFAULT 1000,
  discount_amount DECIMAL(12,2) NOT NULL DEFAULT 0,
  discount_reason VARCHAR(160) NOT NULL DEFAULT '',
  credit_used DECIMAL(12,2) NOT NULL DEFAULT 0,
  notes VARCHAR(1000) NOT NULL DEFAULT '',
  CONSTRAINT fk_tickets_client FOREIGN KEY (client_id) REFERENCES clients(id),
  CONSTRAINT fk_tickets_user FOREIGN KEY (created_by) REFERENCES app_users(id),
  INDEX ix_tickets_client_date (client_id, created_at),
  INDEX ix_tickets_created_at (created_at)
) ENGINE=InnoDB;

-- 8. Articles d'un ticket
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
  INDEX ix_items_photo_hash (photo_hash),
  INDEX ix_items_pickup_status (expected_pickup_at, status)
) ENGINE=InnoDB;

-- 9. Paiements encaissés
CREATE TABLE IF NOT EXISTS payments (
  id CHAR(36) PRIMARY KEY,
  ticket_id CHAR(36) NOT NULL,
  amount DECIMAL(12,2) NOT NULL,
  method ENUM('Cash','MobileMoney','BankTransfer','Other') NOT NULL,
  paid_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  created_by CHAR(36) NOT NULL,
  CONSTRAINT fk_payments_ticket FOREIGN KEY (ticket_id) REFERENCES tickets(id),
  CONSTRAINT fk_payments_user FOREIGN KEY (created_by) REFERENCES app_users(id),
  INDEX ix_payments_date (paid_at),
  INDEX ix_payments_paid_at (paid_at)
) ENGINE=InnoDB;

-- 10. Dépenses de caisse
CREATE TABLE IF NOT EXISTS cash_expenses (
  id CHAR(36) PRIMARY KEY,
  category VARCHAR(100) NOT NULL,
  description VARCHAR(500) NOT NULL DEFAULT '',
  amount DECIMAL(12,2) NOT NULL,
  spent_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  created_by CHAR(36) NOT NULL,
  CONSTRAINT fk_expenses_user FOREIGN KEY (created_by) REFERENCES app_users(id),
  INDEX ix_expenses_date (spent_at),
  INDEX ix_expenses_spent_at (spent_at)
) ENGINE=InnoDB;

-- 11. Historique d'audit des opérations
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
  INDEX ix_history_date (occurred_at),
  INDEX ix_history_occurred_at (occurred_at)
) ENGINE=InnoDB;

-- 12. Commandes web & demandes de ramassage à domicile
CREATE TABLE IF NOT EXISTS pickup_requests (
  id CHAR(36) PRIMARY KEY,
  request_code VARCHAR(32) NOT NULL UNIQUE,
  customer_name VARCHAR(160) NOT NULL,
  phone_number VARCHAR(40) NOT NULL,
  whatsapp_number VARCHAR(40) NULL,
  email VARCHAR(190) NULL,
  pickup_address VARCHAR(300) NOT NULL,
  preferred_pickup_at DATETIME(6) NOT NULL,
  is_express BOOLEAN NOT NULL DEFAULT FALSE,
  items_json TEXT NOT NULL,
  estimated_total DECIMAL(12,2) NOT NULL DEFAULT 0,
  notes VARCHAR(1000) NOT NULL DEFAULT '',
  status ENUM('Pending','Scheduled','PickedUpByCourier','ConvertedToTicket','Cancelled') NOT NULL DEFAULT 'Pending',
  assigned_courier VARCHAR(120) NULL,
  client_id CHAR(36) NULL,
  ticket_id CHAR(36) NULL,
  created_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  updated_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
  INDEX ix_pickup_status_date (status, preferred_pickup_at),
  INDEX ix_pickup_code (request_code),
  INDEX ix_pickup_phone (phone_number)
) ENGINE=InnoDB;

-- 13. Historique des conversations avec l'Agent IA
CREATE TABLE IF NOT EXISTS assistant_conversations (
  id CHAR(36) PRIMARY KEY,
  user_id CHAR(36) NOT NULL,
  title VARCHAR(160) NOT NULL,
  created_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  updated_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
  CONSTRAINT fk_ai_conv_user FOREIGN KEY (user_id) REFERENCES app_users(id) ON DELETE CASCADE,
  INDEX ix_ai_conv_user_updated (user_id, updated_at)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS assistant_messages (
  id CHAR(36) PRIMARY KEY,
  conversation_id CHAR(36) NOT NULL,
  role ENUM('user','assistant') NOT NULL,
  content TEXT NOT NULL,
  model VARCHAR(120) NULL,
  executed_tools_json TEXT NULL,
  actions_json TEXT NULL,
  created_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  CONSTRAINT fk_ai_msg_conv FOREIGN KEY (conversation_id) REFERENCES assistant_conversations(id) ON DELETE CASCADE,
  INDEX ix_ai_msg_conv_created (conversation_id, created_at)
) ENGINE=InnoDB;

-- Synchronisation finale de l'état d'installation
INSERT INTO installation_state (id, is_configured)
SELECT 1, EXISTS(SELECT 1 FROM app_users)
ON DUPLICATE KEY UPDATE is_configured = VALUES(is_configured);
