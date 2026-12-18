namespace IronNet.Core.Common;

/// <summary>
/// Opt-in optimistic concurrency for an entity. Add the interface to an
/// entity and call modelBuilder.ApplyIronNetConventions() (IronNet.Data):
/// the stamp becomes a concurrency token and IronNetSaveChangesInterceptor
/// renews it on every update. When two users edit the same row, the second
/// SaveChanges fails with DbUpdateConcurrencyException, which
/// ExceptionHandlingMiddleware answers with 409 instead of silently
/// overwriting the first user's change.
/// <para>
/// A Guid stamp is used instead of a SQL Server rowversion so it works the
/// same on every database provider. Send the stamp to the client with the
/// entity and back with the update command, then set it on the entity
/// before saving (EF compares the original value).
/// </para>
/// </summary>
public interface IConcurrencyAware
{
    Guid ConcurrencyStamp { get; set; }
}
