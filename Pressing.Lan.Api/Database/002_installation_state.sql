-- Migration si la base MariaDB initiale a été créée avant installation_state.
CREATE TABLE IF NOT EXISTS installation_state (
  id TINYINT PRIMARY KEY,
  is_configured BOOLEAN NOT NULL DEFAULT FALSE
) ENGINE=InnoDB;

INSERT INTO installation_state (id, is_configured)
SELECT 1, EXISTS(SELECT 1 FROM app_users)
ON DUPLICATE KEY UPDATE id = VALUES(id);
