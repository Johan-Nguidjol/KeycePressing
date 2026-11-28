-- Sessions persistantes pour Pressing.Lan.Api (stockage par empreinte SHA-256 du jeton).
CREATE TABLE IF NOT EXISTS app_sessions (
  token_hash CHAR(64) PRIMARY KEY,
  user_id CHAR(36) NOT NULL,
  expires_at DATETIME(6) NOT NULL,
  created_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  CONSTRAINT fk_sessions_user FOREIGN KEY (user_id) REFERENCES app_users(id) ON DELETE CASCADE,
  INDEX ix_sessions_user (user_id),
  INDEX ix_sessions_expires (expires_at)
) ENGINE=InnoDB;
