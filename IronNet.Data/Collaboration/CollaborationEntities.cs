using System.Globalization;
using IronNet.Core.Entity;
using IronNet.Core.Events;
using IronNet.Core.MultiTenancy;

namespace IronNet.Data.Collaboration;

/// <summary>
/// What a comment, attachment or activity belongs to: a type name and the record's id as text, so one table
/// serves every entity without a foreign key per type.
/// </summary>
public readonly record struct EntityRef(string Type, string Id)
{
    /// <summary>The entity's class name and its id ("Order", "42").</summary>
    public static EntityRef Of<T>(object id) => new(typeof(T).Name, Convert.ToString(id, CultureInfo.InvariantCulture) ?? "");

    public override string ToString() => $"{Type}:{Id}";
}

/// <summary>A comment on a record ("EntityComments"). Replies point to their top-level comment with <see cref="ParentId"/>.</summary>
public class EntityComment : Entity<Guid>, ITenantEntity
{
    public string TenantId { get; set; } = "";
    public string EntityType { get; set; } = "";
    public string EntityId { get; set; } = "";
    public string AuthorId { get; set; } = "";
    public string Body { get; set; } = "";
    /// <summary>Top-level comment this one answers; replies are one level deep.</summary>
    public Guid? ParentId { get; set; }
    /// <summary>Mentioned user ids, comma separated (see <see cref="MentionIds"/>).</summary>
    public string? Mentions { get; set; }
    public DateTime? EditedAt { get; set; }

    public IReadOnlyList<string> MentionIds()
        => string.IsNullOrEmpty(Mentions) ? [] : Mentions.Split(',', StringSplitOptions.RemoveEmptyEntries);

    public EntityRef Target => new(EntityType, EntityId);
}

/// <summary>A file attached to a record ("EntityAttachments"); the bytes live in <c>IStorageService</c>.</summary>
public class EntityAttachment : Entity<Guid>, ITenantEntity
{
    public string TenantId { get; set; } = "";
    public string EntityType { get; set; } = "";
    public string EntityId { get; set; } = "";
    /// <summary>The name the user uploaded; shown and used as the download name.</summary>
    public string FileName { get; set; } = "";
    public string? ContentType { get; set; }
    public long Size { get; set; }
    /// <summary>The storage location to pass to <c>IStorageService.GetAsync</c>.</summary>
    public string FileLocation { get; set; } = "";
    public string UploadedBy { get; set; } = "";

    public EntityRef Target => new(EntityType, EntityId);
}

/// <summary>
/// One line of a record's history ("ActivityEntries"): who did what, with optional JSON data. Append-only,
/// so it has no soft delete.
/// </summary>
public class ActivityEntry : ITenantEntity
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = "";
    public string EntityType { get; set; } = "";
    public string EntityId { get; set; } = "";
    /// <summary>Null for the system (jobs, webhooks).</summary>
    public string? ActorId { get; set; }
    /// <summary>A short stable word the client translates ("commented", "status.changed"); see <see cref="ActivityVerbs"/>.</summary>
    public string Verb { get; set; } = "";
    public string? Data { get; set; }
    public DateTime At { get; set; }

    public EntityRef Target => new(EntityType, EntityId);
}

/// <summary>The verbs the comment and attachment services record.</summary>
public static class ActivityVerbs
{
    public const string Commented = "commented";
    public const string CommentEdited = "comment.edited";
    public const string CommentDeleted = "comment.deleted";
    public const string Attached = "attached";
    public const string AttachmentDeleted = "attachment.deleted";
}

/// <summary>
/// Raised when a comment is saved. It goes through the outbox, so handlers (notify the mentioned users, the
/// record's owner…) run only after the comment is committed.
/// </summary>
public sealed record CommentAdded(Guid CommentId, string EntityType, string EntityId, string AuthorId, Guid? ParentId,
    IReadOnlyList<string> Mentioned) : IDomainEvent;

/// <summary>Raised when an attachment is saved.</summary>
public sealed record AttachmentAdded(Guid AttachmentId, string EntityType, string EntityId, string UploadedBy, string FileName) : IDomainEvent;
