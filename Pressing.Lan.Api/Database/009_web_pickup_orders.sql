USE pressing_lan;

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
