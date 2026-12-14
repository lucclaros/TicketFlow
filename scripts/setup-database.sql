-- Creates the development and test roles and databases. Run once, as a PostgreSQL superuser.
-- Passwords are read from environment variables so that they never live in the repository.
\set ON_ERROR_STOP on
\getenv app_password TICKETFLOW_APP_PASSWORD
\getenv test_password TICKETFLOW_TEST_PASSWORD

CREATE ROLE ticketflow_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD :'app_password';
CREATE ROLE ticketflow_test LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD :'test_password';

CREATE DATABASE ticketflow OWNER ticketflow_app;
CREATE DATABASE ticketflow_test OWNER ticketflow_test;

REVOKE CONNECT ON DATABASE ticketflow FROM PUBLIC;
REVOKE CONNECT ON DATABASE ticketflow_test FROM PUBLIC;
