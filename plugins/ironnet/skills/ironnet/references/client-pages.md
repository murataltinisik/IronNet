<!-- Generated from IronNet.Client by scripts/sync-templates.py (/ironnet:sync-skill). -->
# Client screens

Every menu screen of the IronNet Client: route, the roles and permission its menu entry needs
(`src/app/nav.ts`, the same as the API's list query), its component and the endpoints it calls.
Signed-out pages: `/login`, `/register`, `/forgot-password`.

| Route | Menu label | Needs | Component | Calls |
|---|---|---|---|---|
| `/` | `nav.dashboard` | signed in | `DashboardPage` (DashboardPage.tsx) | `GET /auditlogs/user/{userId}`<br>`GET /roles`<br>`GET /systemcontrol/info`<br>`GET /users`<br>`POST /systemcontrol/maintenance/disable`<br>`POST /systemcontrol/maintenance/enable` |
| `/profile` | `nav.profile` | signed in | `ProfilePage` (ProfilePage.tsx) | `PATCH /users/me/email`<br>`POST /users/me/email/change`<br>`POST /users/me/email/verification`<br>`POST /users/me/email/verify` |
| `/settings` | `nav.settings` | signed in | `SettingsPage` (SettingsPage.tsx) | `DELETE /usersettings/{id}`<br>`GET /usersettings`<br>`GET /usersettings/by-user`<br>`POST /usersettings` |
| `/users` | `nav.users` | SUPER_ADMIN, SYSTEM_MANAGER, `Users.List` | `UsersPage` (UsersPage.tsx) | `DELETE /users/{id}`<br>`GET /users`<br>`PATCH /users/{id}/password`<br>`PATCH /users/{id}/restore`<br>`POST /users`<br>`PUT /users/{id}` |
| `/roles` | `nav.roles` | SUPER_ADMIN, `Roles.List` | `RolesPage` (accessPages.tsx) | `DELETE /roles/{id}`<br>`GET /roles`<br>`PATCH /roles/{id}/restore`<br>`POST /roles`<br>`PUT /roles/{id}` |
| `/permissions` | `nav.permissions` | SUPER_ADMIN, `Permissions.List` | `PermissionsPage` (accessPages.tsx) | `DELETE /permissions/{id}`<br>`GET /permissions`<br>`PATCH /permissions/{id}/restore`<br>`POST /permissions`<br>`PUT /permissions/{id}` |
| `/assignments` | `nav.assignments` | SUPER_ADMIN | `AssignmentsPage` (AssignmentsPage.tsx) | `DELETE /userpermissions/{id}`<br>`DELETE /userroles/{id}`<br>`GET /permissions/lookup`<br>`GET /roles/lookup`<br>`GET /users/lookup`<br>`POST /userpermissions`<br>`POST /userroles` |
| `/sessions` | `nav.sessions` | SUPER_ADMIN, USER_MANAGER, `Sessions.List` | `SessionsPage` (HistoryPages.tsx) | `GET /usersessions/page/{page}/size/{size}`<br>`POST /usersessions/{historyId}/logout` |
| `/api-keys` | `nav.apiKeys` | SUPER_ADMIN, `ApiKeys.List` | `ApiKeysPage` (ApiKeysPage.tsx) | `GET /apikeys`<br>`PATCH /apikeys/{id}/regenerate`<br>`PATCH /apikeys/{id}/status`<br>`POST /apikeys`<br>`POST /apikeys/send-code` |
| `/metadata-keys` | `nav.metaDataKeys` | SUPER_ADMIN, SYSTEM_MANAGER | `MetaDataKeysPage` (accessPages.tsx) | `DELETE /metadatakeys/{id}`<br>`GET /metadatakeys`<br>`PATCH /metadatakeys/{id}/restore`<br>`POST /metadatakeys`<br>`PUT /metadatakeys/{id}` |
| `/user-metadata` | `nav.userMetaData` | SUPER_ADMIN, SYSTEM_MANAGER, `UserMetaDatas.List` | `UserMetaDataPage` (UserMetaDataPage.tsx) | `DELETE /usermetadatas/{id}`<br>`GET /metadatakeys/lookup`<br>`GET /usermetadatas/user/{userId}`<br>`POST /usermetadatas` |
| `/audit-logs` | `nav.auditLogs` | SUPER_ADMIN, `AuditLogs.List` | `AuditLogsPage` (AuditLogsPage.tsx) | `GET /auditlogs/export`<br>`GET /auditlogs/user/{userId}` |
| `/logs` | `nav.logs` | SUPER_ADMIN, `Logs.List` | `LogsPage` (LogsPage.tsx) | `GET /logs`<br>`GET /logs/export` |
| `/login-history` | `nav.loginHistory` | SUPER_ADMIN | `LoginHistoryPage` (HistoryPages.tsx) | `GET /loginhistories` |
| `/verification-codes` | `nav.verificationCodes` | SUPER_ADMIN, `VerificationCodes.List` | `VerificationCodesPage` (HistoryPages.tsx) | `GET /verificationcodes/by-user/{userId}` |
| `/blacklist` | `nav.blacklist` | SUPER_ADMIN, SYSTEM_MANAGER, `BlackListIps.List` | `BlacklistPage` (BlacklistPage.tsx) | `DELETE /blacklistips/{id}`<br>`GET /blacklistips`<br>`PATCH /blacklistips/{id}/restore`<br>`POST /blacklistips` |
| `/backups` | `nav.backups` | SUPER_ADMIN, SYSTEM_MANAGER, `Backups.List` | `BackupsPage` (BackupsPage.tsx) | `GET /backups`<br>`GET /backups/{id}/download`<br>`POST /backups` |
