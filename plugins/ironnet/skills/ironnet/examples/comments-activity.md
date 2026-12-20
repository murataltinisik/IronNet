# Comments, attachments and a history tab on an entity

Orders get comments with replies and mentions, attached files and an activity feed. API in
`references/data.md` → Comments, attachments and activity.

```csharp
// Program.cs (attachments need storage: AddIronNetStorage)
builder.Services.AddIronNetCollaboration<AppDbContext>(builder.Configuration);
// OnModelCreating, before ApplyIronNetMultiTenancy / ApplyIronNetConventions:
modelBuilder.ApplyIronNetCollaboration();
// then: dotnet ef migrations add Collaboration
```

## Check the record first

`IComments` and `IAttachments` check who wrote a comment, not who may see the order. Load the order with
its own rules in every command and query, or a user can comment on (or read the files of) any order id.

```csharp
public async Task<Order> MustBeVisibleAsync(Guid orderId, CancellationToken ct)
    => await orders.GetSingleAsync(x => x.Id == orderId && (canSeeAll || x.UserId == currentUserId), cancellationToken: ct)
       ?? throw new OrderNotFoundException(localization.Translate("Exceptions.Order.NotFound"));
```

## Commands and queries

```csharp
[RequirePermission("Orders.Comment")]
public class AddOrderCommentCommand : ICommand<Guid>
{
    public Guid OrderId { get; set; }
    public string Body { get; set; } = "";
    public Guid? ReplyTo { get; set; }
    public List<string> Mentions { get; set; } = [];   // user ids picked in the client's @ list
}
// handler: await rules.MustBeVisibleAsync(...); return (await comments.AddAsync(EntityRef.Of<Order>(request.OrderId),
//          request.Body, request.ReplyTo, request.Mentions, cancellationToken)).Id;
// no SaveChanges: the command's transaction saves the comment, its activity line and the CommentAdded outbox message

[RequirePermission("Orders.Read")]
public class GetOrderCommentsQuery : IRequest<IReadOnlyList<CommentThread>> { public Guid OrderId { get; set; } }

[RequirePermission("Orders.Comment")]
public class EditOrderCommentCommand : ICommand<bool> { public Guid CommentId { get; set; } public string Body { get; set; } = ""; }
// only the author or "Comments.Moderate" (403 otherwise); DeleteAsync also removes the replies
```

Attachments: the controller turns `IFormFile` into a stream, as in `examples/upload.md`.

```csharp
[RequirePermission("Orders.Attach")]
public class AttachOrderFileCommand : ICommand<Guid>
{
    public Guid OrderId { get; set; }
    [NoSanitize] public Stream Content { get; set; } = Stream.Null;
    public string FileName { get; set; } = "";
    public string? ContentType { get; set; }
}
// handler: (await attachments.AddAsync(EntityRef.Of<Order>(id), request.Content, request.FileName, request.ContentType, ct)).Id

// download: var file = await attachments.OpenAsync(id, ct);  return File(file.Content, file.Attachment.ContentType ?? "application/octet-stream", file.Attachment.FileName);
// or a signed link on S3/Azure: await attachments.UrlAsync(id, TimeSpan.FromMinutes(5), ct)
```

A recurring job removes deleted files: `await attachments.PurgeDeletedAsync(TimeSpan.FromDays(30), ct)` (it saves
by itself).

## History tab

```csharp
activity.Record(EntityRef.Of<Order>(order.Id), "status.changed", new { from = old, to = order.Status });   // in the command
var page = await activity.ForAsync(EntityRef.Of<Order>(id), take: 30, before: request.Before, ct);        // newest first
```

The client translates the verb (`commented`, `attached`, `status.changed`…) with its own keys and reads `Data` as JSON.

## Mentions become notifications

```csharp
public sealed class NotifyMentioned(INotificationService notifications) : INotificationHandler<CommentAdded>
{
    public Task Handle(CommentAdded e, CancellationToken ct) => e.Mentioned.Count == 0 ? Task.CompletedTask
        : notifications.SendAsync(new NotificationMessage { Type = "comment.mention", Title = "Notifications.Mentioned",
            Link = $"/orders/{e.EntityId}" }, e.Mentioned, ct);
}
```

It runs from the outbox after the commit. Permissions to seed: `Orders.Comment`, `Orders.Attach`,
`Comments.Moderate` (admins). Language keys: `Exceptions.Collaboration.*`, `Notifications.Mentioned`.
