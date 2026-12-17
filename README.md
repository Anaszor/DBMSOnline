# DBMSOnline Studio

A browser-based multi-engine database workbench and reporting tool built with ASP.NET Core 9 and Angular 19. Connect to PostgreSQL, SQL Server, Oracle, MySQL, MongoDB, or SQLite from any browser without installing desktop clients.

[![.NET 9](https://img.shields.io/badge/.NET-9.0%20%2F%2010.0-0e7490)](https://dotnet.microsoft.com/)
[![Angular](https://img.shields.io/badge/Angular-19-334155)](https://angular.io/)
[![TypeScript](https://img.shields.io/badge/TypeScript-5.x-334155)](https://www.typescriptlang.org/)
[![SignalR](https://img.shields.io/badge/SignalR-Streaming-475569)](https://dotnet.microsoft.com/apps/aspnet/signalr)
[![Encryption](https://img.shields.io/badge/Encryption-AES--256--GCM-15803d)](https://en.wikipedia.org/wiki/Galois/Counter_Mode)
[![License](https://img.shields.io/badge/License-MIT-475569)](LICENSE)

## Overview

DBMSOnline Studio replaces local desktop clients (SSMS, pgAdmin, SQL Developer, DBeaver) with a single web interface. Developers, DBAs, and analysts can keep connections open to cloud-managed instances (AWS RDS, Azure SQL, GCP Cloud SQL, Render, Supabase, Neon, Oracle OCI, MongoDB Atlas), remote VPS servers, or local SQLite files, and switch between them from the sidebar without reloading the session.

### Supported engines

| Engine | Tested targets | Authentication |
| --- | --- | --- |
| PostgreSQL | Render, Supabase, Neon, AWS RDS, self-hosted | Password, TLS/SSL, connection string |
| Microsoft SQL Server | Azure SQL, AWS RDS, on-premise, Express | SQL auth, Windows integrated auth, connection string |
| Oracle Database | Oracle Cloud (OCI), Autonomous DB, 19c/21c | Standard auth, TNS / service name, EZConnect |
| MySQL / MariaDB | AWS Aurora, Cloud SQL, PlanetScale, DigitalOcean | Native password, TLS/SSL, connection string |
| MongoDB | MongoDB Atlas, self-hosted replica sets | SCRAM-SHA-256, `mongodb+srv` URI |
| SQLite | Local files, shared volumes, demo databases | Direct file path or in-memory |

---

## Interface walkthrough

### 1. SQL editor, syntax highlighting, and Gemini Copilot repair

Write and run queries across open tabs with live SQL syntax coloring, line numbers, keyboard execution (`F5` or `Ctrl+Enter`), and JSON/CSV export.

#### Dialect and schema error repair

If a query fails because of a dialect mismatch or an unknown column (for example, running T-SQL `TOP 5` and `Unit_Price` against a SQLite table), Gemini Copilot inspects the active schema and proposes a corrected query.

![Gemini Copilot query repair](docs/screenshots/01a_query_autofix_suggestion.png)

#### Applying the fix

Clicking **Apply and run** replaces the query with the repaired statement (`SELECT * FROM Products ORDER BY Price DESC LIMIT 5;`), runs it against the active database, and reports row count and execution time.

![SQL query editor results](docs/screenshots/01_query_editor.png)

#### Schema completions

As you type, the completion popover reads tables, columns, primary keys (`PK`), foreign keys (`FK`), and SQL conditions from the active schema.

![SQL editor schema completions](docs/screenshots/01c_sql_editor_autosuggest.png)

### 2. Data grid and inline row editing

Browse table rows with server-side pagination, column types, primary key markers, and modal dialogs for inserting, editing, or deleting individual records.

![Data grid view](docs/screenshots/02_data_grid.png)

### 3. Schema diagram

Inspect tables, columns, and primary/foreign key relationships on a draggable canvas. Create new tables or connect relationships directly from the toolbar.

![Schema diagram](docs/screenshots/03_er_diagram.png)

### 4. Security audit logs

Every executed query and snapshot action is logged with timestamp, client IP, role, engine, database name, SQL text, duration, and pass/fail status.

![Security audit trail](docs/screenshots/04_audit_logs.png)

### 5. BI studio

Build multi-page visual dashboards directly on top of your database tables with bar, column, line, pie, donut, KPI, and date-hierarchy slicer cards. Dashboards can be saved into snapshot slots or exported as `.dbdash`, standalone HTML, JSON, or PNG.

![BI studio](docs/screenshots/05_bi_reporting.png)

### 6. Admin console and RBAC

Switch between Super Admin and Org Admin views to manage organizations, invite workspace members with role-based permissions (DBA, Developer, Auditor), and trigger database maintenance jobs.

![Admin console](docs/screenshots/06_admin_console.png)

### 7. Multi-engine connection profiles

Add, edit, and test connections across all six supported providers with optional TLS/SSL enforcement, read-only mode, or raw connection strings. Credentials are encrypted with AES-256-GCM before being stored.

![Database connection modal](docs/screenshots/07_connection_modal.png)

### 8. Snapshot backup and restore

Generate full database snapshot files, review previous backups for the active connection, or restore a database from a saved SQL script.

![Create backup snapshot modal](docs/screenshots/08_backup_restore_modal.png)

---

## Architecture

The backend follows a four-layer onion layout (`Domain`, `Application`, `Infrastructure`, `Api`), with database providers isolated behind `IDbProvider` and resolved through `DbProviderFactory`.

```mermaid
graph TD
    UI["Frontend: Angular 19 SPA (TypeScript + SignalR)"]
    API["API: DBMSOnline.Api (ASP.NET Core 9 Controllers & Hubs)"]
    APP["Application: DBMSOnline.Application (Services, DTOs, Validators)"]
    INFRA["Infrastructure: DBMSOnline.Infrastructure (DB Providers, AES-GCM, EF Core)"]
    DOM["Domain: DBMSOnline.Domain (Entities, Enums, Interfaces)"]

    UI -->|HTTP / WebSocket| API
    API --> APP
    APP --> DOM
    INFRA --> DOM
    INFRA --> APP
    API --> INFRA
```

| Layer | Stack | Role |
| --- | --- | --- |
| Backend API | C# / .NET 9 & 10 | REST controllers, middleware, SignalR hub |
| Real-time | ASP.NET Core SignalR | Progress updates and audit streaming |
| Providers | Npgsql, SqlClient, MySqlConnector, SQLite, Oracle, MongoDB | Engine-specific execution and schema introspection |
| Frontend | Angular 19 SPA | SQL editor, data grid, ER canvas, BI studio, admin console |
| Security | AES-256-GCM, SSRF guard, AST query checker | Encrypted credentials, loopback/metadata protection, data masking |
| Validation | FluentValidation | Request DTO validation |

---

## Getting started

### Prerequisites

- [.NET 9 SDK](https://dotnet.microsoft.com/download) or newer
- [Node.js](https://nodejs.org/) v18+ and npm v9+ (only needed if modifying the frontend)

### Run locally

The backend ships with an embedded SQLite metadata store and a pre-seeded demo database (`demo_dbms.db`), plus the pre-built Angular bundle in `wwwroot`.

```bash
git clone https://github.com/Anaszor/DBMSOnline.git
cd DBMSOnline/backend/DBMSOnline.Api
dotnet restore
dotnet run --urls http://localhost:5123
```

Open:
- Application: `http://localhost:5123`
- Swagger UI: `http://localhost:5123/swagger`

### Frontend development

```bash
cd frontend/dbms-online-ui
npm install
npm start
```

To rebuild the production Angular bundle into the backend `wwwroot` folder:

```bash
npx ng build --output-path=../../backend/DBMSOnline.Api/wwwroot
```

(Note: Angular 19 outputs into `wwwroot/browser`; move its contents up into `wwwroot/` so ASP.NET static files serve `index.html` at the root.)

---

## Security controls

| Control | Class | Behavior |
| --- | --- | --- |
| Credential encryption | `AesGcmEncryptionService` | Encrypts saved passwords and connection strings with AES-256-GCM |
| SSRF protection | `SsrfGuardService` | Blocks restricted hostnames and cloud metadata IP ranges |
| Query safety checks | `QuerySafetyEngine` | Flags high-risk operations (unfiltered deletes, truncates, drops) before execution |
| Sensitive column masking | `MaskingService` | Masks columns matching secret/password/token patterns in result sets |
| Audit trail | `AuditLogger` | Records query text, duration, client IP, role, and outcome to `AuditLogs` |

---

## REST API reference

| Area | Endpoint | Purpose |
| --- | --- | --- |
| Connections | `GET /api/connections` | List saved connection profiles |
| | `POST /api/connections` | Create or update an encrypted connection profile |
| | `POST /api/connections/test` | Verify connectivity before saving |
| | `DELETE /api/connections/{id}` | Remove a connection profile |
| Schema | `GET /api/schema/databases/{id}` | List accessible databases |
| | `GET /api/schema/tables/{id}` | List tables, views, and approximate row counts |
| | `GET /api/schema/columns/{id}` | Inspect column names, types, nullability, and keys |
| | `GET /api/schema/relations/{id}` | Fetch foreign key relationships for the ER diagram |
| Queries | `POST /api/query/execute` | Execute SQL with safety checks and telemetry |
| Data grid | `POST /api/data/page` | Fetch paginated, sorted table rows |
| | `POST /api/data/mutate` | Insert, update, or delete a single row |
| Backup & restore | `POST /api/backuprestore/backup` | Create a database snapshot |
| | `POST /api/backuprestore/restore` | Restore a database from a snapshot script |
| Import & export | `POST /api/importexport/export-table` | Export table or database to SQL, CSV, or JSON |
| | `POST /api/importexport/import-table` | Import CSV, JSON, or SQL scripts |
| BI studio | `GET /api/reporting/analytics` | Retrieve saved visuals and analytics metrics |
| | `POST /api/reporting/reports` | Save or update a dashboard visual |
| Audit | `GET /api/audit` | Query recorded security audit entries |

---

## Author & license

- **Anas Al-Zoriqi** ([@Anaszor](https://github.com/Anaszor))
- Licensed under the [MIT License](LICENSE).
