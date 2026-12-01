# API reference

Base path: `/api/v1`. Interactive documentation: `/swagger` (Development only).

## Authentication

1. `POST /api/v1/auth/login` with `{ "userName": "...", "password": "..." }`.
2. Send the returned `accessToken` on every request: `Authorization: Bearer <accessToken>`.
   In Swagger: click **Authorize** and paste the token.
3. The access token lasts 15 minutes. Call `POST /api/v1/auth/refresh` with the header `X-CSRF: 1` to get a new one. The refresh cookie is sent by the browser automatically.

Every endpoint requires login **unless marked Anonymous** below. Anonymous calls to any other URL, including ones that don't exist, get `401`.

## Error format

Every error response uses the standard **problem details** format (`Content-Type: application/problem+json`):

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": { "password": ["Password must contain a digit (0-9)."] },
  "traceId": "0HN..."
}
```

| Status | Meaning |
|---|---|
| 400 | Invalid input (`errors` lists each field) or a business rule was broken |
| 401 | Not logged in, token expired or invalid, or login failed |
| 403 | Logged in, but your role is not allowed to do this |
| 404 | Record not found |
| 409 | Conflict, e.g. user name already taken |
| 429 | Too many requests; wait a minute (`Retry-After` header) |
| 500 | Unexpected error. Give the `traceId` to the administrator. |

Stack traces, SQL and other internal details are never returned.

## Endpoints

### Health

| Method | Route | Access | Description |
|---|---|---|---|
| GET | `/api/v1/health` | Anonymous | API and database health. 200 Healthy / 503 Unhealthy. Only the overall status is returned. |

### Auth (`/api/v1/auth`)

| Method | Route | Access | Body | Success | Notes |
|---|---|---|---|---|---|
| POST | `/login` | Anonymous, 10/min per IP | `LoginRequest { userName, password }` | 200 `LoginResponse { accessToken, accessTokenExpiresAtUtc, user }` + refresh cookie | 401 with the same message for every failure. 5 wrong passwords lock the account for 15 min. |
| POST | `/refresh` | Anonymous + refresh cookie, header `X-CSRF: 1` | – | 200 `LoginResponse` + new cookie | 401 → log in again. 400 if the header is missing. |
| POST | `/logout` | Anonymous, header `X-CSRF: 1` | – | 204 | Revokes the refresh token and clears the cookie |
| GET | `/me` | Staff or Admin | – | 200 `UserSummary { id, userName, fullName, roles }` | |
| POST | `/change-password` | Staff or Admin | `{ currentPassword, newPassword }` | 204 | Signs out all of your sessions |

There is **no** registration endpoint.

### Users (`/api/v1/users`) — Admin only

| Method | Route | Body | Success | Errors |
|---|---|---|---|---|
| GET | `/` | – | 200 `UserResponse[]` | |
| GET | `/{id}` | – | 200 `UserResponse` | 404 |
| POST | `/` | `{ userName, fullName, email?, password, role }` (role: `Admin` or `Staff`) | 201 `UserResponse` | 400, 409 duplicate user name |
| PUT | `/{id}` | `{ fullName, email?, role }` | 200 `UserResponse` | 400 (e.g. demoting the last Admin), 404 |
| POST | `/{id}/deactivate` | – | 200 `UserResponse` | 400 (yourself or the last active Admin), 404 |
| POST | `/{id}/activate` | – | 200 `UserResponse` | 404 |
| POST | `/{id}/reset-password` | `{ newPassword }` | 204 | 400 weak password, 404 |

`UserResponse = { id, userName, fullName, email, role, isActive, isLockedOut, createdAtUtc }`. It never includes a password hash.

Password rules: 10–128 characters, at least one uppercase letter, one lowercase letter, one digit, and 4 different characters.
