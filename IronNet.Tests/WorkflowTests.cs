using IronNet.Core.Entity;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Workflows;
using IronNet.Data.Workflows;
using IronNet.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IronNet.Tests.Workflows;

public enum ExpenseState { Draft, Pending, Approved, Rejected, Cancelled }
public enum ExpenseAction { Submit, Approve, Reject, Cancel }

public class Expense : Entity<Guid>, IHasState<ExpenseState>
{
    public string OwnerId { get; set; } = "";
    public decimal Amount { get; set; }
    public ExpenseState State { get; set; }
}

public sealed class ExpenseWorkflow : Workflow<Expense, ExpenseState, ExpenseAction>
{
    public ExpenseWorkflow()
    {
        Permit(ExpenseState.Draft, ExpenseAction.Submit, ExpenseState.Pending)
            .When((e, u) => e.OwnerId == u.UserId, "Exceptions.Expense.NotOwner");
        Permit(ExpenseState.Pending, ExpenseAction.Approve, ExpenseState.Approved)
            .RequirePermission("Expenses.Approve")
            .When((e, u) => e.OwnerId != u.UserId, "Exceptions.Expense.OwnApproval");
        Permit(ExpenseState.Pending, ExpenseAction.Reject, ExpenseState.Rejected)
            .RequirePermission("Expenses.Approve").RequireComment();
        Permit([ExpenseState.Draft, ExpenseState.Pending], ExpenseAction.Cancel, ExpenseState.Cancelled);
    }
}

public class WorkflowContext(DbContextOptions<WorkflowContext> options) : DbContext(options)
{
    public DbSet<Expense> Expenses => Set<Expense>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Expense>().Ignore(e => e.DomainEvents);
        modelBuilder.ApplyIronNetWorkflows();
    }
}

public class WorkflowTests : IAsyncLifetime
{
    private readonly SqliteConnection _db = new("DataSource=:memory:");
    private readonly TestUser _user = new();
    private ServiceProvider _services = null!;
    private readonly string _owner = TestUser.NewId();
    private readonly string _manager = TestUser.NewId();

    public async Task InitializeAsync()
    {
        await _db.OpenAsync();
        var services = new ServiceCollection();
        services.AddSingleton<ICurrentUserService>(_user);
        services.AddSingleton<ILocalizationService, TestLocalization>();
        services.AddDbContext<WorkflowContext>(o => o.UseSqlite(_db));
        services.AddIronNetWorkflows<WorkflowContext>(typeof(ExpenseWorkflow).Assembly);
        _services = services.BuildServiceProvider();
        await using var scope = _services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<WorkflowContext>().Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await _services.DisposeAsync();
        await _db.DisposeAsync();
    }

    private async Task<Guid> NewExpense()
    {
        await using var scope = _services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<WorkflowContext>();
        var expense = new Expense { Id = Guid.NewGuid(), OwnerId = _owner, Amount = 120 };
        context.Add(expense);
        await context.SaveChangesAsync();
        return expense.Id;
    }

    private async Task Fire(Guid id, ExpenseAction action, string? comment = null)
    {
        await using var scope = _services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<WorkflowContext>();
        var expense = await context.Expenses.SingleAsync(e => e.Id == id);
        scope.ServiceProvider.GetRequiredService<IWorkflowService>().Fire(scope.ServiceProvider.GetRequiredService<ExpenseWorkflow>(), expense, action, comment);
        await context.SaveChangesAsync();
    }

    private async Task<ExpenseState> StateOf(Guid id)
    {
        await using var scope = _services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<WorkflowContext>().Expenses.SingleAsync(e => e.Id == id)).State;
    }

    [Fact]
    public async Task An_expense_goes_through_approval_with_history_and_event()
    {
        var id = await NewExpense();
        _user.SignIn(_owner);
        await Fire(id, ExpenseAction.Submit);
        _user.SignIn(_manager, permissions: ["Expenses.Approve"]);
        await Fire(id, ExpenseAction.Approve, "  ok  ");
        Assert.Equal(ExpenseState.Approved, await StateOf(id));

        await using var scope = _services.CreateAsyncScope();
        var history = await scope.ServiceProvider.GetRequiredService<IWorkflowService>().HistoryAsync("Expense", id);
        Assert.Equal(["Draft>Pending", "Pending>Approved"], history.Select(h => $"{h.From}>{h.To}").ToArray());
        Assert.Equal(_owner, history[0].UserId);
        Assert.Equal((_manager, "ok"), (history[1].UserId, history[1].Comment));
    }

    [Fact]
    public async Task The_event_is_raised_on_the_entity()
    {
        var expense = new Expense { Id = Guid.NewGuid(), OwnerId = _owner };
        _user.SignIn(_owner);
        await using var scope = _services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<WorkflowContext>().Add(expense);
        scope.ServiceProvider.GetRequiredService<IWorkflowService>().Fire(new ExpenseWorkflow(), expense, ExpenseAction.Submit);
        var changed = Assert.IsType<WorkflowStateChanged>(Assert.Single(expense.DomainEvents));
        Assert.Equal(("Expense", expense.Id.ToString(), "Draft", "Pending", "Submit"), (changed.Workflow, changed.EntityId, changed.From, changed.To, changed.Trigger));
    }

    [Fact]
    public async Task Rules_permissions_and_states_are_enforced()
    {
        var id = await NewExpense();
        _user.SignIn(_manager, permissions: ["Expenses.Approve"]);
        Assert.Equal(400, (await Assert.ThrowsAsync<WorkflowRuleException>(() => Fire(id, ExpenseAction.Submit))).StatusCode);
        Assert.Equal(409, (await Assert.ThrowsAsync<InvalidTransitionException>(() => Fire(id, ExpenseAction.Approve))).StatusCode);

        _user.SignIn(_owner, permissions: ["Expenses.Approve"]);
        await Fire(id, ExpenseAction.Submit);
        var own = await Assert.ThrowsAsync<WorkflowRuleException>(() => Fire(id, ExpenseAction.Approve));
        Assert.Equal("Exceptions.Expense.OwnApproval", own.Message);

        _user.SignIn(TestUser.NewId());
        await Assert.ThrowsAsync<ForbiddenException>(() => Fire(id, ExpenseAction.Approve));

        _user.SignIn(_manager, permissions: ["Expenses.Approve"]);
        Assert.Equal("Exceptions.Workflow.CommentRequired", (await Assert.ThrowsAsync<WorkflowRuleException>(() => Fire(id, ExpenseAction.Reject, " "))).Message);
        await Fire(id, ExpenseAction.Reject, "missing receipt");
        Assert.Equal(ExpenseState.Rejected, await StateOf(id));
        await Assert.ThrowsAsync<InvalidTransitionException>(() => Fire(id, ExpenseAction.Cancel));
    }

    [Fact]
    public void Available_lists_what_the_user_may_do()
    {
        var workflow = new ExpenseWorkflow();
        var expense = new Expense { OwnerId = _owner, State = ExpenseState.Pending };
        Assert.Equal([ExpenseAction.Cancel], workflow.Available(expense, new TestUser().SignIn(_owner, permissions: ["Expenses.Approve"])).Where(a => a != ExpenseAction.Reject));
        Assert.Equal([ExpenseAction.Approve, ExpenseAction.Reject, ExpenseAction.Cancel], workflow.Available(expense, new TestUser().SignIn(_manager, permissions: ["Expenses.Approve"])));
        Assert.Equal([ExpenseAction.Cancel], workflow.Available(expense, new TestUser().SignIn(_manager)));
        Assert.Equal("Expense", workflow.Name);
    }

    private sealed class Twice : Workflow<Expense, ExpenseState, ExpenseAction>
    {
        public Twice()
        {
            Permit(ExpenseState.Draft, ExpenseAction.Submit, ExpenseState.Pending);
            Permit(ExpenseState.Draft, ExpenseAction.Submit, ExpenseState.Approved);
        }
    }

    [Fact]
    public void A_transition_cannot_be_defined_twice()
        => Assert.Throws<InvalidOperationException>(() => new Twice());
}
