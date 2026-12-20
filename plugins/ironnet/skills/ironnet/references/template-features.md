<!-- Generated from IronNet.TestAPI by scripts/sync-templates.py (/ironnet:sync-skill). -->
# Template requests

Every request of the Web API template: route, kind, who may call it, cache. Projects made from
the template start with these; read the file before changing one. "anonymous" means
`[AllowAnonymousRequest]`; an empty roles/permission cell on a non-anonymous request means any
signed-in user.

## ApiKeys

| Request | Route | Kind | Roles | Permission | Cache | Clears |
|---|---|---|---|---|---|---|
| `CreateApiKeyCommand` | `POST api/v1/ApiKeys` | command, audited | SUPER_ADMIN | `ApiKeys.Create` |  | `ApiKeys` |
| `GetPaginateApiKeyQuery` | `GET api/v1/ApiKeys/page/{page}/size/{size}` | query | SUPER_ADMIN | `ApiKeys.List` | `ApiKeys-page-{Page}-size-{Size}` |  |
| `RegenerateApiKeyCommand` | `PATCH api/v1/ApiKeys/{id}/regenerate` | command, audited | SUPER_ADMIN | `ApiKeys.Regenerate` |  | `ApiKeys` |
| `SendApiKeyCodeCommand` | `POST api/v1/ApiKeys/send-code` | command |  |  |  |  |
| `UpdateStatusApiKeyCommand` | `PATCH api/v1/ApiKeys/{id}/status` | command, audited | SUPER_ADMIN | `ApiKeys.UpdateStatus` |  | `ApiKeys` |

## AuditLogs

| Request | Route | Kind | Roles | Permission | Cache | Clears |
|---|---|---|---|---|---|---|
| `ExportAuditLogQuery` | `GET api/v1/AuditLogs/export` | query, audited | SUPER_ADMIN | `AuditLogs.List` |  |  |
| `GetPaginateAuditLogQuery` | `GET api/v1/AuditLogs/page/{page}/size/{size}` | query |  |  |  |  |
| `GetPaginateByUserAuditLogQuery` | `GET api/v1/AuditLogs/user/{userId}/page/{page}/size/{size}` | query |  |  |  |  |

## Auth

| Request | Route | Kind | Roles | Permission | Cache | Clears |
|---|---|---|---|---|---|---|
| `ForgotPasswordCommand` | `POST api/v1/Auth/forgot-password` | command | anonymous |  |  |  |
| `LoginCommand` | `POST api/v1/Auth/login` | command | anonymous |  |  | `LoginHistories` |
| `LogoutCommand` | `POST api/v1/Auth/logout` | command, audited |  |  |  | `LoginHistories` |
| `RefreshTokenCommand` | `POST api/v1/Auth/refresh-token` | command | anonymous |  |  |  |
| `RegisterCommand` | `POST api/v1/Auth/register` | command | anonymous |  |  | `LoginHistories` |
| `TwoFactorVerifyCommand` | `POST api/v1/Auth/two-factor-verify` | command | anonymous |  |  | `LoginHistories` |

## Backups

| Request | Route | Kind | Roles | Permission | Cache | Clears |
|---|---|---|---|---|---|---|
| `CreateBackupCommand` | `POST api/v1/Backups` | command, audited | SUPER_ADMIN, SYSTEM_MANAGER | `Backups.Create` |  | `Backups` |
| `DownloadBackupQuery` | `GET api/v1/Backups/{id:guid}/download` | query, audited | SUPER_ADMIN, SYSTEM_MANAGER | `Backups.Download` |  |  |
| `GetPaginateBackupQuery` | `GET api/v1/Backups/page/{page:int}/size/{size:int}` | query | SUPER_ADMIN, SYSTEM_MANAGER | `Backups.List` | `Backups-page-{Page}-size-{Size}` |  |

## BlackListIps

| Request | Route | Kind | Roles | Permission | Cache | Clears |
|---|---|---|---|---|---|---|
| `CreateBlackListIpCommand` | `POST api/v1/BlackListIps` | command, audited | SUPER_ADMIN, SYSTEM_MANAGER | `BlackListIps.Create` |  | `BlackListIps` |
| `DeleteBlackListIpCommand` | `DELETE api/v1/BlackListIps/{id}` | command, audited | SUPER_ADMIN, SYSTEM_MANAGER | `BlackListIps.Delete` |  | `BlackListIps` |
| `GetPaginateBlackListIpQuery` | `GET api/v1/BlackListIps/page/{page}/size/{size}` | query | SUPER_ADMIN, SYSTEM_MANAGER | `BlackListIps.List` | `BlackListIps-page-{Page}-size-{Size}` |  |
| `RestoreBlackListIpCommand` | `PATCH api/v1/BlackListIps/{id}/restore` | command, audited | SUPER_ADMIN, SYSTEM_MANAGER | `BlackListIps.Restore` |  | `BlackListIps` |

## LoginHistories

| Request | Route | Kind | Roles | Permission | Cache | Clears |
|---|---|---|---|---|---|---|
| `GetPaginateLoginHistoryQuery` | `GET api/v1/LoginHistories/page/{page}/size/{size}` | query |  |  | `LoginHistories-page-{Page}-size-{Size}-user-{UserId}-status-{Status} (per user)` |  |

## Logs

| Request | Route | Kind | Roles | Permission | Cache | Clears |
|---|---|---|---|---|---|---|
| `ExportLogQuery` | `GET api/v1/Logs/export` | query, audited | SUPER_ADMIN | `Logs.List` |  |  |
| `GetPaginateLogQuery` | `GET api/v1/Logs/page/{page}/size/{size}` | query |  |  |  |  |

## MetaDataKeys

| Request | Route | Kind | Roles | Permission | Cache | Clears |
|---|---|---|---|---|---|---|
| `CreateMetaDataKeyCommand` | `POST api/v1/MetaDataKeys` | command, audited | SUPER_ADMIN, SYSTEM_MANAGER | `MetaDataKey.Create` |  | `MetaDataKeys` |
| `DeleteMetaDataKeyCommand` | `DELETE api/v1/MetaDataKeys/{id}` | command, audited | SUPER_ADMIN, SYSTEM_MANAGER | `MetaDataKey.Delete` |  | `MetaDataKeys` |
| `GetLookupMetaDataKeyQuery` | `GET api/v1/MetaDataKeys/lookup` | query | SUPER_ADMIN, SYSTEM_MANAGER |  | `MetaDataKeys-lookup` |  |
| `GetPaginateMetaDataKeyQuery` | `GET api/v1/MetaDataKeys/page/{page}/size/{size}` | query | SUPER_ADMIN, SYSTEM_MANAGER |  | `MetaDataKeys-page-{Page}-size-{Size}` |  |
| `RestoreMetaDataKeyCommand` | `PATCH api/v1/MetaDataKeys/{id}/restore` | command, audited | SUPER_ADMIN, SYSTEM_MANAGER | `MetaDataKey.Restore` |  | `MetaDataKeys` |
| `UpdateMetaDataKeyCommand` | `PUT api/v1/MetaDataKeys/{id}` | command, audited | SUPER_ADMIN, SYSTEM_MANAGER | `MetaDataKey.Update` |  | `MetaDataKeys` |

## Permissions

| Request | Route | Kind | Roles | Permission | Cache | Clears |
|---|---|---|---|---|---|---|
| `CreatePermissionCommand` | `POST api/v1/Permissions` | command, audited | SUPER_ADMIN, USER_MANAGER | `Permissions.Create` |  | `Permissions` |
| `DeletePermissionCommand` | `DELETE api/v1/Permissions/{id}` | command, audited | SUPER_ADMIN | `Permissions.Delete` |  | `Permissions` |
| `GetLookupPermissionQuery` | `GET api/v1/Permissions/lookup` | query | SUPER_ADMIN | `Permissions.List` | `Permissions-lookup` |  |
| `GetPaginatePermissionQuery` | `GET api/v1/Permissions/page/{page}/size/{size}` | query | SUPER_ADMIN | `Permissions.List` | `Permissions-page-{Page}-size-{Size}` |  |
| `RestorePermissionCommand` | `PATCH api/v1/Permissions/{id}/restore` | command, audited | SUPER_ADMIN | `Permissions.Restore` |  | `Permissions` |
| `UpdatePermissionCommand` | `PUT api/v1/Permissions/{id}` | command, audited | SUPER_ADMIN, USER_MANAGER | `Permissions.Update` |  | `Permissions` |

## Roles

| Request | Route | Kind | Roles | Permission | Cache | Clears |
|---|---|---|---|---|---|---|
| `CreateRoleCommand` | `POST api/v1/Roles` | command, audited | SUPER_ADMIN, USER_MANAGER | `Roles.Create` |  | `Roles` |
| `DeleteRoleCommand` | `DELETE api/v1/Roles/{id}` | command, audited | SUPER_ADMIN | `Roles.Delete` |  | `Roles` |
| `GetLookupRoleQuery` | `GET api/v1/Roles/lookup` | query | SUPER_ADMIN | `Roles.List` | `Roles-lookup` |  |
| `GetPaginateRoleQuery` | `GET api/v1/Roles/page/{page}/size/{size}` | query | SUPER_ADMIN | `Roles.List` | `Roles-page-{Page}-size-{Size}` |  |
| `RestoreRoleCommand` | `PATCH api/v1/Roles/{id}/restore` | command, audited | SUPER_ADMIN | `Roles.Restore` |  | `Roles` |
| `UpdateRoleCommand` | `PUT api/v1/Roles/{id}` | command, audited | SUPER_ADMIN, USER_MANAGER | `Roles.Update` |  | `Roles` |

## SystemControl

| Request | Route | Kind | Roles | Permission | Cache | Clears |
|---|---|---|---|---|---|---|
| `DisableMaintenanceCommand` | `POST api/v1/SystemControl/maintenance/disable` | command, audited | SUPER_ADMIN, SYSTEM_MANAGER | `System.Maintenance` |  |  |
| `EnableMaintenanceCommand` | `POST api/v1/SystemControl/maintenance/enable` | command, audited | SUPER_ADMIN, SYSTEM_MANAGER | `System.Maintenance` |  |  |
| `GetSystemInfoQuery` | `GET api/v1/SystemControl/info` | query | SUPER_ADMIN |  |  |  |

## UserMetaDatas

| Request | Route | Kind | Roles | Permission | Cache | Clears |
|---|---|---|---|---|---|---|
| `CreateUserMetaDataCommand` | `POST api/v1/UserMetaDatas` | command, audited | SUPER_ADMIN, SYSTEM_MANAGER | `UserMetaDatas.Create` |  | `UserMetaDatas` |
| `DeleteUserMetaDataCommand` | `DELETE api/v1/UserMetaDatas/{id}` | command, audited | SUPER_ADMIN, SYSTEM_MANAGER | `UserMetaDatas.Delete` |  | `UserMetaDatas` |
| `GetPaginateUserMetaDataByUserQuery` | `GET api/v1/UserMetaDatas/user/{userId}/page/{page}/size/{size}` | query | SUPER_ADMIN, SYSTEM_MANAGER | `UserMetaDatas.List` | `UserMetaDatas-by-user-{UserId}-page-{Page}-size-{Size}` |  |

## UserPermissions

| Request | Route | Kind | Roles | Permission | Cache | Clears |
|---|---|---|---|---|---|---|
| `CreateUserPermissionCommand` | `POST api/v1/UserPermissions` | command, audited | SUPER_ADMIN | `UserPermissions.Create` |  | `UserPermissions` |
| `DeleteUserPermissionCommand` | `DELETE api/v1/UserPermissions/{id}` | command, audited | SUPER_ADMIN | `UserPermissions.Delete` |  | `UserPermissions` |

## UserRoles

| Request | Route | Kind | Roles | Permission | Cache | Clears |
|---|---|---|---|---|---|---|
| `CreateUserRoleCommand` | `POST api/v1/UserRoles` | command, audited | SUPER_ADMIN | `UserRoles.Create` |  | `UserRoles` |
| `DeleteUserRoleCommand` | `DELETE api/v1/UserRoles/{id}` | command, audited | SUPER_ADMIN | `UserRoles.Delete` |  | `UserRoles` |

## UserSessions

| Request | Route | Kind | Roles | Permission | Cache | Clears |
|---|---|---|---|---|---|---|
| `GetPaginateSessionQuery` | `GET api/v1/UserSessions/page/{page}/size/{size}` | query | SUPER_ADMIN, USER_MANAGER | `Sessions.List` |  |  |
| `RemoteLogoutSessionCommand` | `POST api/v1/UserSessions/{historyId:guid}/logout` | command, audited | SUPER_ADMIN, USER_MANAGER | `Sessions.RemoteLogout` |  | `UserSessions` |

## UserSettings

| Request | Route | Kind | Roles | Permission | Cache | Clears |
|---|---|---|---|---|---|---|
| `CreateUserSettingCommand` | `POST api/v1/UserSettings` | command, audited |  |  |  | `UserSettings` |
| `DeleteUserSettingCommand` | `DELETE api/v1/UserSettings/{id}` | command, audited |  |  |  | `UserSettings` |
| `GetPaginateUserSettingByUserQuery` | `GET api/v1/UserSettings/by-user/page/{page}/size/{size}` | query |  |  |  |  |
| `GetPaginateUserSettingQuery` | `GET api/v1/UserSettings/page/{page}/size/{size}` | query | SUPER_ADMIN | `UserSettings.List` | `UserSettings-page-{Page}-size-{Size}` |  |

## Users

| Request | Route | Kind | Roles | Permission | Cache | Clears |
|---|---|---|---|---|---|---|
| `ConfirmEmailChangeCommand` | `PATCH api/v1/Users/me/email` | command, audited |  |  |  | `Users` |
| `CreateUserCommand` | `POST api/v1/Users` | command, audited | SUPER_ADMIN, SYSTEM_MANAGER | `Users.Create` |  | `Users` |
| `DeleteUserCommand` | `DELETE api/v1/Users/{id}` | command, audited | SUPER_ADMIN | `Users.Delete` |  | `Users` |
| `ErasePersonalDataCommand` | `POST api/v1/Users/{id}/personal-data/erase` | command, audited | SUPER_ADMIN | `Users.ErasePersonalData` |  | `Users` |
| `ExportMyPersonalDataQuery` | `GET api/v1/Users/me/personal-data` | query |  |  |  |  |
| `ExportPersonalDataQuery` | `GET api/v1/Users/{id}/personal-data` | query | SUPER_ADMIN | `Users.ExportPersonalData` |  |  |
| `GetLookupUserQuery` | `GET api/v1/Users/lookup` | query | SUPER_ADMIN, SYSTEM_MANAGER | `Users.List` | `Users-lookup` |  |
| `GetPaginateUserQuery` | `GET api/v1/Users/page/{page}/size/{size}` | query | SUPER_ADMIN, SYSTEM_MANAGER | `Users.List` | `Users-page-{Page}-size-{Size}` |  |
| `RestoreUserCommand` | `PATCH api/v1/Users/{id}/restore` | command, audited | SUPER_ADMIN | `Users.Restore` |  | `Users` |
| `SendEmailChangeCommand` | `POST api/v1/Users/me/email/change` | command |  |  |  |  |
| `SendEmailVerificationCommand` | `POST api/v1/Users/me/email/verification` | command |  |  |  |  |
| `UpdatePasswordUserCommand` | `PATCH api/v1/Users/{id}/password` | command, audited | SUPER_ADMIN | `Users.UpdatePassword` |  | `Users` |
| `UpdateUserCommand` | `PUT api/v1/Users/{id}` | command, audited | SUPER_ADMIN, SYSTEM_MANAGER | `Users.Update` |  | `Users` |
| `VerifyEmailCommand` | `POST api/v1/Users/me/email/verify` | command, audited |  |  |  | `Users` |

## VerificationCodes

| Request | Route | Kind | Roles | Permission | Cache | Clears |
|---|---|---|---|---|---|---|
| `GetPaginateByUserVerificationCodeQuery` | `GET api/v1/VerificationCodes/by-user/{userId}/page/{page}/size/{size}` | query |  |  |  |  |
| `GetPaginateVerificationCodeQuery` | `GET api/v1/VerificationCodes/page/{page}/size/{size}` | query |  |  |  |  |
