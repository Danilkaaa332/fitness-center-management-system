-- Настройка первоначального пароля выполняется только один раз для локальной базы.
ALTER TABLE club_instance ADD COLUMN admin_setup_completed boolean NOT NULL DEFAULT false;
