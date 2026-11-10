namespace IronNet.Core.Audit;

/// <summary>
/// Defines the standard action names written to the <c>Action</c> column of the audit log.
/// </summary>
/// <remarks>
/// <para>
/// Values are declared as <c>const string</c> rather than an enum so they can be passed directly
/// to attribute constructors (for example <c>[AuditLog(AuditLogType.Create)]</c>) and stored
/// in the database as readable text without any conversion.
/// </para>
/// <para>
/// An action describes <i>what</i> was done. <i>Which</i> entity it was done to is stored
/// separately in the <c>EntityName</c> and <c>EntityId</c> columns, so action names must not
/// include an entity prefix (use <c>Assign</c>, not <c>UserRoles.Assign</c>).
/// </para>
/// <para>
/// The <c>Action</c> column is limited to 50 characters. Keep any new values short,
/// PascalCase and in the form of a verb or verb phrase.
/// </para>
/// </remarks>
public static class ActionLogType
{
    #region Basic CRUD

    /// <summary>
    /// A new record was created.
    /// </summary>
    /// <remarks>
    /// Use for commands that insert a new entity, such as creating a role, a permission
    /// or a metadata key. <c>OldData</c> is empty and <c>NewData</c> holds the created record.
    /// </remarks>
    public const string Create = "Create";

    /// <summary>
    /// An existing record was modified.
    /// </summary>
    /// <remarks>
    /// Use for commands that change one or more fields of an existing entity.
    /// <c>OldData</c> holds the state before the change and <c>NewData</c> the state after it,
    /// which allows the exact difference to be reconstructed later.
    /// </remarks>
    public const string Update = "Update";

    /// <summary>
    /// A record was deleted.
    /// </summary>
    /// <remarks>
    /// Covers both soft deletes (setting <c>IsDeleted</c> and <c>DeletedAt</c>) and hard deletes.
    /// <c>OldData</c> holds the record as it was before deletion so it can be inspected
    /// or restored manually if needed.
    /// </remarks>
    public const string Delete = "Delete";

    /// <summary>
    /// A soft-deleted record was restored.
    /// </summary>
    /// <remarks>
    /// Use for commands that reverse a soft delete by clearing <c>IsDeleted</c> and <c>DeletedAt</c>,
    /// such as restoring a role, a permission or a blacklisted IP entry.
    /// </remarks>
    public const string Restore = "Restore";

    #endregion

    #region Relations

    /// <summary>
    /// A relation was created between two entities.
    /// </summary>
    /// <remarks>
    /// Use when granting something to a user rather than creating a standalone record,
    /// such as assigning a role (<c>UserRoles</c>) or a permission (<c>UserPermissions</c>).
    /// Preferred over <see cref="Create"/> because it reads more clearly in audit reports.
    /// </remarks>
    public const string Assign = "Assign";

    /// <summary>
    /// A previously granted relation or credential was withdrawn.
    /// </summary>
    /// <remarks>
    /// The counterpart of <see cref="Assign"/>. Use when removing a role or permission from a user,
    /// or when invalidating an API key so it can no longer be used.
    /// </remarks>
    public const string Revoke = "Revoke";

    #endregion

    #region Account State

    /// <summary>
    /// An account or record was enabled.
    /// </summary>
    /// <remarks>
    /// Use when setting <c>IsActive</c> to <c>true</c>, for example re-enabling a user account,
    /// an API key or a blacklist entry.
    /// </remarks>
    public const string Activate = "Activate";

    /// <summary>
    /// An account or record was disabled.
    /// </summary>
    /// <remarks>
    /// Use when setting <c>IsActive</c> to <c>false</c>. A deactivated user cannot log in,
    /// and any active session is rejected on the next request or refresh.
    /// </remarks>
    public const string Deactivate = "Deactivate";

    /// <summary>
    /// A user account was locked.
    /// </summary>
    /// <remarks>
    /// Use when setting <c>IsLocked</c> to <c>true</c>, either manually by an administrator
    /// or automatically (for example after too many failed login attempts).
    /// <c>NewData</c> should include <c>LockedUntil</c> when the lock is temporary.
    /// </remarks>
    public const string Lock = "Lock";

    /// <summary>
    /// A user account was unlocked.
    /// </summary>
    /// <remarks>
    /// Use when setting <c>IsLocked</c> to <c>false</c> before the lock would have expired on its own.
    /// </remarks>
    public const string Unlock = "Unlock";

    #endregion

    #region Authentication and Session

    /// <summary>
    /// A user successfully logged in.
    /// </summary>
    /// <remarks>
    /// Failed login attempts are recorded in <c>LoginHistories</c> with their specific
    /// <c>LoginStatusType</c>; the audit log is intended for successful, state-changing events.
    /// </remarks>
    public const string Login = "Login";

    /// <summary>
    /// A user ended their own session.
    /// </summary>
    /// <remarks>
    /// Use when the logout is initiated by the user themselves.
    /// For sessions ended by an administrator, use <see cref="RemoteLogout"/>.
    /// </remarks>
    public const string Logout = "Logout";

    /// <summary>
    /// A user's session was ended by someone else.
    /// </summary>
    /// <remarks>
    /// Use when an administrator terminates another user's session. The <c>UserId</c> column
    /// holds the administrator who performed the action and <c>EntityId</c> holds the affected user,
    /// which makes it possible to tell who logged out whom.
    /// </remarks>
    public const string RemoteLogout = "RemoteLogout";

    /// <summary>
    /// A new user account was registered.
    /// </summary>
    /// <remarks>
    /// Use instead of <see cref="Create"/> for self-service sign-ups, so registrations can be
    /// distinguished from accounts created by an administrator.
    /// </remarks>
    public const string Register = "Register";

    #endregion

    #region Security

    /// <summary>
    /// A user changed their password while logged in.
    /// </summary>
    /// <remarks>
    /// Use when the current password was known and supplied. Never store the old or new password,
    /// or their hashes, in <c>OldData</c> or <c>NewData</c>.
    /// </remarks>
    public const string PasswordChange = "PasswordChange";

    /// <summary>
    /// A user's password was reset through the forgot-password flow.
    /// </summary>
    /// <remarks>
    /// Use when the password was set via a verification code instead of the current password.
    /// Kept separate from <see cref="PasswordChange"/> because resets are a common target
    /// for account takeover and are worth monitoring on their own.
    /// </remarks>
    public const string PasswordReset = "PasswordReset";

    /// <summary>
    /// A user confirmed ownership of their email address.
    /// </summary>
    /// <remarks>
    /// Use when <c>IsEmailConfirmed</c> is set to <c>true</c> after a successful verification code check.
    /// </remarks>
    public const string EmailVerify = "EmailVerify";

    /// <summary>
    /// Two-factor authentication was turned on for an account.
    /// </summary>
    /// <remarks>
    /// Use when <c>IsTwoFactorEnabled</c> is set to <c>true</c>.
    /// </remarks>
    public const string TwoFactorEnable = "TwoFactorEnable";

    /// <summary>
    /// Two-factor authentication was turned off for an account.
    /// </summary>
    /// <remarks>
    /// Use when <c>IsTwoFactorEnabled</c> is set to <c>false</c>. This weakens account security,
    /// so it is a good candidate for alerting if it happens unexpectedly.
    /// </remarks>
    public const string TwoFactorDisable = "TwoFactorDisable";

    #endregion

    #region Keys and Tokens

    /// <summary>
    /// A new secret or credential was generated.
    /// </summary>
    /// <remarks>
    /// Use when creating an API key or any other secret. Only metadata such as the key name
    /// and expiration should be logged; the secret itself or its hash must never be stored.
    /// </remarks>
    public const string Generate = "Generate";

    /// <summary>
    /// An existing secret was replaced with a new one.
    /// </summary>
    /// <remarks>
    /// Use when an API key is regenerated while keeping the same record, so the old secret stops
    /// working and the new one takes its place. As with <see cref="Generate"/>,
    /// never log the secret value.
    /// </remarks>
    public const string Rotate = "Rotate";

    #endregion

    #region Data Transfer

    /// <summary>
    /// Data was exported out of the system.
    /// </summary>
    /// <remarks>
    /// Use for bulk downloads such as CSV or Excel exports. Exports can contain personal data,
    /// so recording who exported what is important for data protection compliance.
    /// </remarks>
    public const string Export = "Export";

    /// <summary>
    /// Data was imported into the system in bulk.
    /// </summary>
    /// <remarks>
    /// Use for bulk inserts or updates from a file. <c>NewData</c> can hold a summary
    /// (for example the number of records processed) instead of every imported row.
    /// </remarks>
    public const string Import = "Import";

    /// <summary>
    /// A file was uploaded to storage.
    /// </summary>
    /// <remarks>
    /// Use when a file is written to the configured storage path. <c>NewData</c> should include
    /// the stored file name, size and content type.
    /// </remarks>
    public const string Upload = "Upload";

    /// <summary>
    /// A file was downloaded from storage.
    /// </summary>
    /// <remarks>
    /// Use only for sensitive files where access needs to be tracked; logging every download
    /// of public assets would quickly fill the audit table.
    /// </remarks>
    public const string Download = "Download";

    #endregion

    #region Workflow

    /// <summary>
    /// A pending request or record was approved.
    /// </summary>
    /// <remarks>
    /// Use in approval flows where an action requires confirmation by another user.
    /// </remarks>
    public const string Approve = "Approve";

    /// <summary>
    /// A pending request or record was rejected.
    /// </summary>
    /// <remarks>
    /// The counterpart of <see cref="Approve"/>. <c>NewData</c> can include the rejection reason.
    /// </remarks>
    public const string Reject = "Reject";

    #endregion

    #region System

    /// <summary>
    /// The application was put into maintenance mode.
    /// </summary>
    /// <remarks>
    /// While maintenance mode is on, only users with the configured exempt roles can access the API.
    /// Logging this records who took the system offline and when.
    /// </remarks>
    public const string MaintenanceEnable = "MaintenanceEnable";

    /// <summary>
    /// The application was taken out of maintenance mode.
    /// </summary>
    /// <remarks>
    /// The counterpart of <see cref="MaintenanceEnable"/>. Together they allow the exact
    /// duration of each maintenance window to be calculated from the audit log.
    /// </remarks>
    public const string MaintenanceDisable = "MaintenanceDisable";

    #endregion
}