---
type: llm
---

Passes when: the answer is in Turkish (code in English); it registers AddIronNetCollaboration<TContext>
and ApplyIronNetCollaboration(); the command is an ICommand with a permission, calls IComments.AddAsync with
EntityRef.Of<Order>(...), parentId and mentions, and does not call SaveChanges; it checks that the user may see
the order before commenting; the notification is an INotificationHandler<CommentAdded> (outbox, after commit)
using INotificationService for e.Mentioned. Fails if mentions are notified inside the command handler before
the commit, or if the order's visibility is not checked.
