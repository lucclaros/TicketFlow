-- Sets up what TicketFlow AI needs in PostgreSQL (AD-03), on a new or an existing installation. Run it as a
-- superuser, after setup-database.sql or setup-e2e-database.sql; in Compose, with
-- docker compose run --rm setup-ai. Running it again changes nothing, except that the passwords it sets
-- are stored again, with a new salt.
--
-- In each TicketFlow database that exists, it creates the vector extension, which only a superuser can
-- create. It creates the group role that the migrations grant the AI service's privileges to, and the AI
-- service's login roles, each of which can connect to its own database only. It takes TEMPORARY away from
-- PUBLIC on those databases, so only their owners can create temporary tables. The migrations stop, with
-- a message that names this script, when the extension or the group role is missing.
--
-- Passwords are read from environment variables, so that they never live in the repository. A login role
-- whose variable is not set, or is empty, is skipped with a message.
--
--   Login role           Database          Password variable
--   ticketflow_ai        ticketflow        TICKETFLOW_AI_DB_PASSWORD
--   ticketflow_ai_test   ticketflow_test   TICKETFLOW_AI_TEST_DB_PASSWORD
--   ticketflow_ai_e2e    ticketflow_e2e    TICKETFLOW_AI_E2E_DB_PASSWORD
--
-- psql's test_database variable names another test database, whose name must end with _test:
--   psql -v test_database=ticketflow_review_test -f scripts/setup-ai.sql
\set ON_ERROR_STOP on

\if :{?test_database}
\else
    \set test_database ticketflow_test
\endif

-- The checks read the name from the session, because psql does not interpolate inside a DO block.
SELECT set_config('setup_ai.test_database', :'test_database', false) AS test_database \gset
DO $$
BEGIN
    IF NOT (SELECT rolsuper FROM pg_roles WHERE rolname = current_user) THEN
        RAISE EXCEPTION 'setup-ai.sql must run as a superuser: only a superuser can create the vector extension.';
    END IF;
    IF NOT EXISTS (SELECT FROM pg_available_extensions WHERE name = 'vector') THEN
        RAISE EXCEPTION 'pgvector is not installed on this server. Install it first: see "pgvector" in README.md.';
    END IF;
    IF current_setting('setup_ai.test_database') !~ '^ticketflow_([a-z0-9]+_)*test$' THEN
        RAISE EXCEPTION 'test_database must name a TicketFlow test database, ending with _test, not "%".',
            current_setting('setup_ai.test_database');
    END IF;
END
$$;

SELECT
    EXISTS (SELECT FROM pg_database WHERE datname = 'ticketflow') AS has_dev,
    EXISTS (SELECT FROM pg_database WHERE datname = :'test_database') AS has_test,
    EXISTS (SELECT FROM pg_database WHERE datname = 'ticketflow_e2e') AS has_e2e
\gset

-- The group role. It cannot log in. Its attributes are set on every run, so a change by hand is undone.
SELECT NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'ticketflow_ai_access') AS create_role \gset
\if :create_role
    CREATE ROLE ticketflow_ai_access NOLOGIN;
\endif
ALTER ROLE ticketflow_ai_access NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;

-- ticketflow_ai, for the development database.
\unset password
\getenv password TICKETFLOW_AI_DB_PASSWORD
\if :{?password}
    SELECT :'password' <> '' AS password_set \gset
\else
    \set password_set false
\endif
\if :password_set
    SELECT NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'ticketflow_ai') AS create_role \gset
    \if :create_role
        CREATE ROLE ticketflow_ai LOGIN;
    \endif
    ALTER ROLE ticketflow_ai LOGIN INHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS
        PASSWORD :'password';
    SELECT NOT pg_has_role('ticketflow_ai', 'ticketflow_ai_access', 'USAGE') AS grant_group \gset
    \if :grant_group
        GRANT ticketflow_ai_access TO ticketflow_ai WITH INHERIT TRUE;
    \endif
    \if :has_dev
        GRANT CONNECT ON DATABASE ticketflow TO ticketflow_ai;
    \else
        \echo 'ticketflow does not exist yet: run this script again after creating it, so ticketflow_ai can connect.'
    \endif
\else
    \echo 'Skipped ticketflow_ai: TICKETFLOW_AI_DB_PASSWORD is not set.'
\endif

-- ticketflow_ai_test, for the test database.
\unset password
\getenv password TICKETFLOW_AI_TEST_DB_PASSWORD
\if :{?password}
    SELECT :'password' <> '' AS password_set \gset
\else
    \set password_set false
\endif
\if :password_set
    SELECT NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'ticketflow_ai_test') AS create_role \gset
    \if :create_role
        CREATE ROLE ticketflow_ai_test LOGIN;
    \endif
    ALTER ROLE ticketflow_ai_test LOGIN INHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS
        PASSWORD :'password';
    SELECT NOT pg_has_role('ticketflow_ai_test', 'ticketflow_ai_access', 'USAGE') AS grant_group \gset
    \if :grant_group
        GRANT ticketflow_ai_access TO ticketflow_ai_test WITH INHERIT TRUE;
    \endif
    \if :has_test
        GRANT CONNECT ON DATABASE :"test_database" TO ticketflow_ai_test;
    \else
        \echo :test_database 'does not exist yet: run this script again after creating it, so ticketflow_ai_test can connect.'
    \endif
\else
    \echo 'Skipped ticketflow_ai_test: TICKETFLOW_AI_TEST_DB_PASSWORD is not set.'
\endif

-- ticketflow_ai_e2e, for the E2E database.
\unset password
\getenv password TICKETFLOW_AI_E2E_DB_PASSWORD
\if :{?password}
    SELECT :'password' <> '' AS password_set \gset
\else
    \set password_set false
\endif
\if :password_set
    SELECT NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'ticketflow_ai_e2e') AS create_role \gset
    \if :create_role
        CREATE ROLE ticketflow_ai_e2e LOGIN;
    \endif
    ALTER ROLE ticketflow_ai_e2e LOGIN INHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS
        PASSWORD :'password';
    SELECT NOT pg_has_role('ticketflow_ai_e2e', 'ticketflow_ai_access', 'USAGE') AS grant_group \gset
    \if :grant_group
        GRANT ticketflow_ai_access TO ticketflow_ai_e2e WITH INHERIT TRUE;
    \endif
    \if :has_e2e
        GRANT CONNECT ON DATABASE ticketflow_e2e TO ticketflow_ai_e2e;
    \else
        \echo 'ticketflow_e2e does not exist yet: run this script again after creating it, so ticketflow_ai_e2e can connect.'
    \endif
\else
    \echo 'Skipped ticketflow_ai_e2e: TICKETFLOW_AI_E2E_DB_PASSWORD is not set.'
\endif
\unset password

-- PostgreSQL lets PUBLIC create temporary tables in a new database. The AI roles need none, so only the
-- owners keep that privilege, which is theirs explicitly (R-006-2).
\if :has_dev
    REVOKE TEMPORARY ON DATABASE ticketflow FROM PUBLIC;
\endif
\if :has_test
    REVOKE TEMPORARY ON DATABASE :"test_database" FROM PUBLIC;
\endif
\if :has_e2e
    REVOKE TEMPORARY ON DATABASE ticketflow_e2e FROM PUBLIC;
\endif

-- The extension, in each TicketFlow database that exists. An existing one is kept as it is.
\if :has_dev
    \connect ticketflow
    CREATE EXTENSION IF NOT EXISTS vector;
\endif
\if :has_test
    \connect :test_database
    CREATE EXTENSION IF NOT EXISTS vector;
\endif
\if :has_e2e
    \connect ticketflow_e2e
    CREATE EXTENSION IF NOT EXISTS vector;
\endif
