-- Creates the role and database for the end-to-end tests (see e2e/README.md). Run as a PostgreSQL superuser.
-- The password is read from an environment variable so that it never lives in the repository.
\set ON_ERROR_STOP on
\getenv e2e_password TICKETFLOW_E2E_DB_PASSWORD

CREATE ROLE ticketflow_e2e LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD :'e2e_password';
CREATE DATABASE ticketflow_e2e OWNER ticketflow_e2e;
REVOKE CONNECT ON DATABASE ticketflow_e2e FROM PUBLIC;
