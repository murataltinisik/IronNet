using System.Text.Json;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace IronNet.Data.Collaboration;

/// <summary>Options "IronNet:Services:Collaboration".</summary>
public sealed class CollaborationOptions : IValidatedOptions
{
    public int MaxCommentLength { get; set; } = 10_000;
    /// <summary>Users with this permission may edit and delete anyone's comments and attachments.</summary>
    public string ModeratePermission { get; set; } = "Comments.Moderate";
    /// <summary>Storage sub-folder of attachments.</summary>
    public string StorageFolder { get; set; } = "attachments";
    /// <summary>Whether comments and attachments write to the activity feed.</summary>
    public bool RecordActivity { get; set; } = true;

    public IEnumerable<string> Validate()
        => new OptionErrors().AtLeast(MaxCommentLength, 1, nameof(MaxCommentLength)).Required(StorageFolder, nameof(StorageFolder));
}

public sealed record CommentThread(EntityComment Comment, IReadOnlyList<EntityComment> Replies);

public interface IComments
{
    /// <summary>
    /// Adds a comment by the current user (a reply when <paramref name="parentId"/> is given; replies to a
    /// reply join its thread). Raises <see cref="CommentAdded"/>. Saved with your SaveChanges.
    /// </summary>
    Task<EntityComment> AddAsync(EntityRef target, string body, Guid? parentId = null, IEnumerable<string>? mentions = null,
        CancellationToken cancellationToken = default);
    /// <summary>Only the author or a moderator; otherwise 403.</summary>
    Task<EntityComment> EditAsync(Guid id, string body, CancellationToken cancellationToken = default);
    /// <summary>Soft-deletes the comment and its replies. Only the author or a moderator.</summary>
    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
    /// <summary>Top-level comments, oldest first, each with its replies.</summary>
    Task<IReadOnlyList<CommentThread>> ListAsync(EntityRef target, CancellationToken cancellationToken = default);
    Task<int> CountAsync(EntityRef target, CancellationToken cancellationToken = default);
}

public sealed record AttachmentContent(EntityAttachment Attachment, Stream Content);

public interface IAttachments
{
    /// <summary>
    /// Stores the file at once (the storage's upload checks apply) and adds the row, which your SaveChanges
    /// commits. Raises <see cref="AttachmentAdded"/>.
    /// </summary>
    Task<EntityAttachment> AddAsync(EntityRef target, Stream content, string fileName, string? contentType = null,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<EntityAttachment>> ListAsync(EntityRef target, CancellationToken cancellationToken = default);
    /// <summary>The file's stream; 404 when the row or the file is gone. Dispose the stream.</summary>
    Task<AttachmentContent> OpenAsync(Guid id, CancellationToken cancellationToken = default);
    /// <summary>A signed download link when the storage supports it (S3, Azure), otherwise null: stream with OpenAsync.</summary>
    Task<string?> UrlAsync(Guid id, TimeSpan expiresIn, CancellationToken cancellationToken = default);
    /// <summary>Soft-deletes the row; the file stays until <see cref="PurgeDeletedAsync"/>. Only the uploader or a moderator.</summary>
    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
    /// <summary>
    /// Removes the files and rows of attachments deleted more than <paramref name="olderThan"/> ago, and saves.
    /// Run it from a job; returns how many were removed.
    /// </summary>
    Task<int> PurgeDeletedAsync(TimeSpan olderThan, CancellationToken cancellationToken = default);
}

public interface IActivityFeed
{
    /// <summary>Adds an entry by the current user (or the system); <paramref name="data"/> is stored as JSON.</summary>
    ActivityEntry Record(EntityRef target, string verb, object? data = null);
    /// <summary>Newest first; page with <paramref name="before"/> (the last entry's At).</summary>
    Task<IReadOnlyList<ActivityEntry>> ForAsync(EntityRef target, int take = 50, DateTime? before = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ActivityEntry>> ByActorAsync(string actorId, int take = 50, DateTime? before = null, CancellationToken cancellationToken = default);
}

public sealed class ActivityFeed<TContext>(TContext context, ICurrentUserService? user = null, TimeProvider? time = null)
    : IActivityFeed where TContext : DbContext
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public ActivityEntry Record(EntityRef target, string verb, object? data = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(verb);
        var entry = new ActivityEntry
        {
            Id = Guid.NewGuid(),
            EntityType = target.Type,
            EntityId = target.Id,
            ActorId = user?.IsAuthenticated == true ? user.UserId : null,
            Verb = verb,
            Data = data is null ? null : JsonSerializer.Serialize(data, data.GetType(), Json),
            At = _time.GetUtcNow().UtcDateTime,
        };
        context.Set<ActivityEntry>().Add(entry);
        return entry;
    }

    public async Task<IReadOnlyList<ActivityEntry>> ForAsync(EntityRef target, int take = 50, DateTime? before = null, CancellationToken cancellationToken = default)
        => await Page(context.Set<ActivityEntry>().Where(a => a.EntityType == target.Type && a.EntityId == target.Id), take, before, cancellationToken);

    public async Task<IReadOnlyList<ActivityEntry>> ByActorAsync(string actorId, int take = 50, DateTime? before = null, CancellationToken cancellationToken = default)
        => await Page(context.Set<ActivityEntry>().Where(a => a.ActorId == actorId), take, before, cancellationToken);

    private static Task<List<ActivityEntry>> Page(IQueryable<ActivityEntry> query, int take, DateTime? before, CancellationToken ct)
    {
        if (before is { } b) query = query.Where(a => a.At < b);
        return query.AsNoTracking().OrderByDescending(a => a.At).ThenByDescending(a => a.Id).Take(Math.Clamp(take, 1, 500)).ToListAsync(ct);
    }
}

/// <summary>Shared checks of the comment and attachment services.</summary>
internal static class Collab
{
    public static string Actor(ICurrentUserService? user, ILocalizationService? localization)
        => user is { IsAuthenticated: true, UserId: { Length: > 0 } id }
            ? id
            : throw new UnauthenticatedException(Text(localization, "Exceptions.Collaboration.SignIn", "Sign in to continue."));

    public static void EnsureOwner(string ownerId, ICurrentUserService? user, CollaborationOptions options, ILocalizationService? localization)
    {
        string actor = Actor(user, localization);
        if (actor == ownerId || user!.HasPermission(options.ModeratePermission)) return;
        throw new ForbiddenException(Text(localization, "Exceptions.Collaboration.NotOwner", "Only the author can change this."));
    }

    public static string Text(ILocalizationService? localization, string key, string fallback, params object[] args)
    {
        string? text = localization?.Translate(key, args);
        return string.IsNullOrEmpty(text) || text == key ? fallback : text;
    }

    public static async Task<T> FindAsync<T>(DbContext context, Guid id, ILocalizationService? localization, CancellationToken ct) where T : class
    {
        var row = await context.Set<T>().FindAsync([id], ct);
        // FindAsync skips query filters for tracked rows, so a deleted or other-tenant row must be checked here.
        if (row is null || row is Core.Common.ISoftDelete { IsDeleted: true } || !await Visible(context, row, ct))
            throw new NotFoundException(Text(localization, "Exceptions.Collaboration.NotFound", "The record was not found."));
        return row;
    }

    private static async Task<bool> Visible<T>(DbContext context, T row, CancellationToken ct) where T : class
    {
        if (context.Entry(row).State == EntityState.Added) return true;
        var id = context.Entry(row).Property("Id").CurrentValue;
        return await context.Set<T>().AnyAsync(e => EF.Property<Guid>(e, "Id") == (Guid)id!, ct);
    }
}

public sealed class CommentService<TContext>(TContext context, IOptions<CollaborationOptions> options, IActivityFeed activity,
    ICurrentUserService? user = null, ILocalizationService? localization = null, TimeProvider? time = null)
    : IComments where TContext : DbContext
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private CollaborationOptions Options => options.Value;

    private string CleanBody(string body)
    {
        body = (body ?? "").Trim();
        if (body.Length == 0)
            throw new SafeException(Collab.Text(localization, "Exceptions.Collaboration.EmptyComment", "The comment is empty."));
        if (body.Length > Options.MaxCommentLength)
            throw new SafeException(Collab.Text(localization, "Exceptions.Collaboration.CommentTooLong",
                $"The comment is longer than {Options.MaxCommentLength} characters.", Options.MaxCommentLength));
        return body;
    }

    public async Task<EntityComment> AddAsync(EntityRef target, string body, Guid? parentId = null, IEnumerable<string>? mentions = null,
        CancellationToken cancellationToken = default)
    {
        string author = Collab.Actor(user, localization);
        body = CleanBody(body);
        if (parentId is { } pid)
        {
            var parent = await Collab.FindAsync<EntityComment>(context, pid, localization, cancellationToken);
            if (parent.EntityType != target.Type || parent.EntityId != target.Id)
                throw new SafeException(Collab.Text(localization, "Exceptions.Collaboration.WrongThread", "The reply belongs to another record."));
            parentId = parent.ParentId ?? parent.Id;
        }

        var mentioned = (mentions ?? []).Where(m => !string.IsNullOrWhiteSpace(m) && m != author).Select(m => m.Trim()).Distinct().ToList();
        var now = _time.GetUtcNow().UtcDateTime;
        var comment = new EntityComment
        {
            Id = Guid.NewGuid(),
            EntityType = target.Type,
            EntityId = target.Id,
            AuthorId = author,
            Body = body,
            ParentId = parentId,
            Mentions = mentioned.Count == 0 ? null : string.Join(',', mentioned),
            CreatedAt = now,
            UpdatedAt = now,
        };
        comment.AddDomainEvent(new CommentAdded(comment.Id, target.Type, target.Id, author, parentId, mentioned));
        context.Set<EntityComment>().Add(comment);
        if (Options.RecordActivity) activity.Record(target, ActivityVerbs.Commented, new { commentId = comment.Id, parentId });
        return comment;
    }

    public async Task<EntityComment> EditAsync(Guid id, string body, CancellationToken cancellationToken = default)
    {
        var comment = await Collab.FindAsync<EntityComment>(context, id, localization, cancellationToken);
        Collab.EnsureOwner(comment.AuthorId, user, Options, localization);
        comment.Body = CleanBody(body);
        comment.EditedAt = comment.UpdatedAt = _time.GetUtcNow().UtcDateTime;
        if (Options.RecordActivity) activity.Record(comment.Target, ActivityVerbs.CommentEdited, new { commentId = comment.Id });
        return comment;
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var comment = await Collab.FindAsync<EntityComment>(context, id, localization, cancellationToken);
        Collab.EnsureOwner(comment.AuthorId, user, Options, localization);
        var now = _time.GetUtcNow().UtcDateTime;
        var replies = await context.Set<EntityComment>().Where(c => c.ParentId == comment.Id).ToListAsync(cancellationToken);
        foreach (var c in replies.Append(comment))
        {
            c.IsDeleted = true;
            c.DeletedAt = now;
        }
        if (Options.RecordActivity) activity.Record(comment.Target, ActivityVerbs.CommentDeleted, new { commentId = comment.Id });
    }

    public async Task<IReadOnlyList<CommentThread>> ListAsync(EntityRef target, CancellationToken cancellationToken = default)
    {
        var all = await context.Set<EntityComment>().AsNoTracking()
            .Where(c => c.EntityType == target.Type && c.EntityId == target.Id)
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).ToListAsync(cancellationToken);
        var replies = all.Where(c => c.ParentId is not null).ToLookup(c => c.ParentId!.Value);
        return all.Where(c => c.ParentId is null).Select(c => new CommentThread(c, replies[c.Id].ToList())).ToList();
    }

    public Task<int> CountAsync(EntityRef target, CancellationToken cancellationToken = default)
        => context.Set<EntityComment>().CountAsync(c => c.EntityType == target.Type && c.EntityId == target.Id, cancellationToken);
}

public sealed class AttachmentService<TContext>(TContext context, IStorageService storage, IOptions<CollaborationOptions> options,
    IActivityFeed activity, ICurrentUserService? user = null, ILocalizationService? localization = null, TimeProvider? time = null)
    : IAttachments where TContext : DbContext
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private CollaborationOptions Options => options.Value;

    public async Task<EntityAttachment> AddAsync(EntityRef target, Stream content, string fileName, string? contentType = null,
        CancellationToken cancellationToken = default)
    {
        string uploader = Collab.Actor(user, localization);
        ArgumentNullException.ThrowIfNull(content);
        string name = Path.GetFileName((fileName ?? "").Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(name))
            throw new SafeException(Collab.Text(localization, "Exceptions.Collaboration.FileName", "The file needs a name."));

        var id = Guid.NewGuid();
        var saved = await storage.SaveAsync(content, name, id.ToString("N"), Options.StorageFolder, cancellationToken);
        var now = _time.GetUtcNow().UtcDateTime;
        var attachment = new EntityAttachment
        {
            Id = id,
            EntityType = target.Type,
            EntityId = target.Id,
            FileName = name,
            ContentType = contentType,
            Size = saved.FileSize,
            FileLocation = saved.FileLocation,
            UploadedBy = uploader,
            CreatedAt = now,
            UpdatedAt = now,
        };
        attachment.AddDomainEvent(new AttachmentAdded(id, target.Type, target.Id, uploader, name));
        context.Set<EntityAttachment>().Add(attachment);
        if (Options.RecordActivity) activity.Record(target, ActivityVerbs.Attached, new { attachmentId = id, fileName = name, size = saved.FileSize });
        return attachment;
    }

    public async Task<IReadOnlyList<EntityAttachment>> ListAsync(EntityRef target, CancellationToken cancellationToken = default)
        => await context.Set<EntityAttachment>().AsNoTracking()
            .Where(a => a.EntityType == target.Type && a.EntityId == target.Id)
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id).ToListAsync(cancellationToken);

    public async Task<AttachmentContent> OpenAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var attachment = await Collab.FindAsync<EntityAttachment>(context, id, localization, cancellationToken);
        var stream = await storage.GetAsync(attachment.FileLocation, cancellationToken)
            ?? throw new NotFoundException(Collab.Text(localization, "Exceptions.Collaboration.NotFound", "The record was not found."));
        return new AttachmentContent(attachment, stream);
    }

    public async Task<string?> UrlAsync(Guid id, TimeSpan expiresIn, CancellationToken cancellationToken = default)
    {
        var attachment = await Collab.FindAsync<EntityAttachment>(context, id, localization, cancellationToken);
        return await storage.GetUrlAsync(attachment.FileLocation, expiresIn, attachment.FileName, cancellationToken);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var attachment = await Collab.FindAsync<EntityAttachment>(context, id, localization, cancellationToken);
        Collab.EnsureOwner(attachment.UploadedBy, user, Options, localization);
        attachment.IsDeleted = true;
        attachment.DeletedAt = _time.GetUtcNow().UtcDateTime;
        if (Options.RecordActivity)
            activity.Record(attachment.Target, ActivityVerbs.AttachmentDeleted, new { attachmentId = id, fileName = attachment.FileName });
    }

    public async Task<int> PurgeDeletedAsync(TimeSpan olderThan, CancellationToken cancellationToken = default)
    {
        var cutoff = _time.GetUtcNow().UtcDateTime - olderThan;
        var rows = await context.Set<EntityAttachment>().IgnoreQueryFilters()
            .Where(a => a.IsDeleted && a.DeletedAt <= cutoff).Take(500).ToListAsync(cancellationToken);
        foreach (var row in rows)
            await storage.DeleteAsync(row.FileLocation, cancellationToken);
        // Rows go only after their files, so a failed delete is retried on the next run.
        context.Set<EntityAttachment>().RemoveRange(rows);
        await context.SaveChangesAsync(cancellationToken);
        return rows.Count;
    }
}
