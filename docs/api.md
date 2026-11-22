# Backend Documentation

The Pi NAS Monitoring backend is built with **ASP.NET Core 8 Web API** and provides REST endpoints for authentication, system service management, storage monitoring, and disk diagnostics.

The API runs exclusively on the **Raspberry Pi**. Both the deployed website and the locally developed React frontend connect to this live API.

---

## Overview

The backend is responsible for:

- User authentication using JWT
- Monitoring and managing system services
- Collecting storage information and disk usage
- Monitoring HDD power states
- Communicating with Hard Disk Sentinel
- Caching storage and diagnostics data
- Serving data to the React frontend through a REST API

---

## Technology Stack

| Technology | Purpose |
|---|---|
| ASP.NET Core 8 | Web API |
| JWT Bearer Authentication | Authentication |
| Swagger | API documentation |
| DotNetEnv | Environment variables |
| Linux Commands | System and storage monitoring |
| Hard Disk Sentinel | HDD health diagnostics |

---

## Project Structure

```text
pi-admin-api/
├── Controllers/
│   ├── AuthController.cs
│   ├── StorageController.cs
│   └── SystemController.cs
├── Services/
│   ├── AuthService.cs
│   ├── SystemService.cs
│   ├── StorageSummaryService.cs
│   ├── StorageDetailService.cs
│   ├── HDSentinelService.cs
│   └── DiskDiagnosticsCache.cs
├── Interfaces/
├── Models/
├── Data/
│   └── storageConfig.json
├── Program.cs
├── appsettings.json
└── .env
```

---

## Controllers and Endpoints

| Method | Endpoint | Description |
|---|---|---|
| POST | `/api/auth/login` | Authentication and JWT generation |
| GET | `/api/storage/summary` | Storage summary and disk usage |
| GET | `/api/storage` | All storage details |
| GET | `/api/storage/{uuid}` | Individual drive details |
| GET | `/api/storage/diagnostics` | Cached HDD diagnostics |
| POST | `/api/storage/diagnostics/refresh` | Refresh diagnostics if stale |
| POST | `/api/storage/diagnostics/refresh?force=true` | Force HDSentinel scan |
| GET | `/api/system/services/status` | System service statuses |
| POST | `/api/system/services/statuschange` | Change system service state |

---

## Authentication

The API uses **JWT Bearer Authentication**.

Protected endpoints require:

```http
Authorization: Bearer <your-jwt-token>
```

JWT validation includes issuer, audience, lifetime, and signing key.

---

## Dependency Injection

Application services are registered through ASP.NET Core's built-in dependency injection container.

| Service | Lifetime |
|---|---|
| AuthService | Scoped |
| SystemService | Scoped |
| StorageSummaryService | Singleton |
| StorageDetailService | Scoped |
| HDSentinelService | Singleton |
| DiskDiagnosticsCache | Singleton |

Interfaces are used where appropriate.

---

## Storage Monitoring

The `StorageSummaryService` retrieves storage information using `lsblk`, checks HDD power states using `hdparm`, and reads filesystem usage using `df`.

Drives are identified by UUID because Linux device names may change after reboot.

To avoid unnecessary disk activity:

- Storage summaries are cached for 30 seconds.
- Filesystem usage is refreshed at most every 5 minutes.
- Standby drives return previously cached usage values.
- Filesystem usage is not queried when the drive is in standby or its power state is unknown.

The `StorageDetailService` combines storage information with cached HDD diagnostics.

---

## Hard Disk Sentinel

The `HDSentinelService` collects HDD health, temperature, power-on hours, model, and serial number.

The `DiskDiagnosticsCache` stores diagnostic results with a 5-minute freshness interval.

Diagnostics are not automatically executed by GET requests. A forced refresh requires a POST request and may wake sleeping HDDs.

The frontend displays a confirmation dialog before starting a scan.

The HDSentinel execution timeout is 180 seconds.

---

## Configuration

Application configuration is loaded from:

- `appsettings.json`
- `.env`
- `Data/storageConfig.json`

Sensitive values, including JWT secrets, must remain outside source control.

---

## CORS and Swagger

During development, the Raspberry Pi API accepts requests from configured frontend origins, typically:

```text
http://localhost:5173
http://127.0.0.1:5173
```

Swagger, when enabled, is available through the Raspberry Pi's configured API address:

```text
https://<raspberry-pi-host>/swagger
```

The backend is not started locally during frontend development.

---

## Request Flow

```text
React Frontend
      |
      v
Raspberry Pi API
      |
      v
ASP.NET Core Controllers
      |
      v
Application Services
      |
      v
Linux Commands / HDSentinel
      |
      v
Cached Data / JSON Response
      |
      v
React Frontend
```

---

## Security

- JWT authentication protects API endpoints.
- Unauthorized requests receive `401 Unauthorized`.
- Insufficient permissions may result in `403 Forbidden`.
- Privileged Linux commands require restricted permissions.
- Disk diagnostics may affect physical HDD power states.

---

## Future Improvements

- Persistent storage usage caching with SQLite
- More accurate filesystem capacity reporting
- Refresh tokens and role-based authorization
- Rate limiting and health checks
- Unit and integration tests
- Automated deployment