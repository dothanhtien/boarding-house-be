using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.UnitTests.Entities;

public class TaskItemTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 3, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 10);
    private static readonly Guid OrganizationId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();

    private static TaskItem Manual(string title = "Call the plumber") =>
        TaskItem.CreateManual(
            OrganizationId, propertyId: null, roomId: null, title, description: null, TaskPriority.Normal,
            dueDate: null, assigneeId: null, UserId, Now);

    private static TaskSystemDetails Details(string title = "Record the readings", DateOnly? dueDate = null) =>
        new(
            TaskKinds.MissingUtilityReading, "missing-utility-reading:lease:2026-12", Guid.NewGuid(), Guid.NewGuid(),
            title, TaskPriority.High, dueDate ?? new DateOnly(2026, 12, 5), TaskEntityTypes.Room, Guid.NewGuid(),
            new Dictionary<string, string> { ["readingMonth"] = "2026-12-01" });

    private static TaskItem SystemTask(TaskSystemDetails? details = null) =>
        TaskItem.CreateSystem(OrganizationId, details ?? Details(), Now);

    private static TaskEdit EditOf(TaskItem task) =>
        new(task.Title, task.Description, task.DueDate, task.Priority, task.AssigneeId, task.SnoozedUntil);

    [Fact]
    public void CreateManual_TrimsTitle_AndRecordsOpen()
    {
        var task = Manual("  Call the plumber  ");

        Assert.Equal(("Call the plumber", TaskSource.Manual, TaskKinds.Manual, TaskItemStatus.Open),
            (task.Title, task.Source, task.Kind, task.Status));
        Assert.Null(task.SourceKey);
        var history = Assert.Single(task.StatusHistories);
        Assert.Null(history.OldStatus);
        Assert.Equal((TaskItemStatus.Open, (Guid?)UserId), (history.NewStatus, history.ChangedBy));
    }

    [Fact]
    public void CreateManual_RoomWithoutProperty_Throws()
    {
        var ex = Assert.Throws<DomainException>(() => TaskItem.CreateManual(
            OrganizationId, propertyId: null, Guid.NewGuid(), "Fix the door", null, TaskPriority.Normal, null, null, UserId, Now));

        Assert.Equal(TaskItem.RoomWithoutPropertyMessage, ex.Message);
    }

    [Theory]
    [InlineData("   ")]
    [InlineData("")]
    public void CreateManual_BlankTitle_Throws(string title)
    {
        var ex = Assert.Throws<DomainException>(() => Manual(title));

        Assert.Equal(TaskItem.TitleRequiredMessage, ex.Message);
    }

    [Fact]
    public void CreateSystem_CopiesDetails_AsSystemActor()
    {
        var details = Details();

        var task = SystemTask(details);

        Assert.Equal(TaskSource.System, task.Source);
        Assert.Equal(details.SourceKey, task.SourceKey);
        Assert.Equal(TaskPriority.High, task.Priority);
        Assert.Equal(details.DueDate, task.DueDate);
        Assert.Equal(SentinelActors.System, task.CreatedBy);
        Assert.Equal("2026-12-01", task.Metadata["readingMonth"]);
        Assert.Null(Assert.Single(task.StatusHistories).ChangedBy);
    }

    [Fact]
    public void Refresh_UpdatesTitleAndDueDate_KeepsPriorityAndAssignee()
    {
        var task = SystemTask();
        var assigneeId = Guid.NewGuid();
        task.Update(EditOf(task) with { Priority = TaskPriority.Low, AssigneeId = assigneeId }, UserId, Today);

        task.Refresh(Details("Record the readings again", new DateOnly(2026, 12, 6)));

        Assert.Equal(("Record the readings again", new DateOnly(2026, 12, 6)), (task.Title, task.DueDate));
        Assert.Equal((TaskPriority.Low, (Guid?)assigneeId), (task.Priority, task.AssigneeId));
    }

    [Fact]
    public void Update_SystemTitle_Throws()
    {
        var task = SystemTask();

        var ex = Assert.Throws<DomainException>(() => task.Update(EditOf(task) with { Title = "Something else" }, UserId, Today));

        Assert.Equal(TaskItem.SystemFieldsMessage, ex.Message);
    }

    [Fact]
    public void Update_SnoozeTodayOrEarlier_Throws()
    {
        var task = Manual();

        var ex = Assert.Throws<DomainException>(() => task.Update(EditOf(task) with { SnoozedUntil = Today }, UserId, Today));

        Assert.Equal(TaskItem.SnoozeInPastMessage, ex.Message);
    }

    [Fact]
    public void Update_KeepsAPastSnooze_WhenOtherFieldsChange()
    {
        var task = Manual();
        task.Update(EditOf(task) with { SnoozedUntil = Today.AddDays(1) }, UserId, Today);

        task.Update(EditOf(task) with { Priority = TaskPriority.Urgent }, UserId, Today.AddDays(5));

        Assert.Equal(TaskPriority.Urgent, task.Priority);
    }

    [Fact]
    public void Start_OnlyFromOpen()
    {
        var task = SystemTask();
        task.Start(UserId, Now);

        Assert.Equal(TaskItemStatus.InProgress, task.Status);
        var ex = Assert.Throws<DomainException>(() => task.Start(UserId, Now));
        Assert.Equal(DomainErrorKind.Conflict, ex.Kind);
    }

    [Fact]
    public void Start_ClearsTheSnooze()
    {
        var task = Manual();
        task.Update(EditOf(task) with { SnoozedUntil = Today.AddDays(7) }, UserId, Today);

        task.Start(UserId, Now);

        Assert.Null(task.SnoozedUntil);
    }

    [Fact]
    public void Update_TitleTooLong_ThrowsTheValidatorMessage()
    {
        var task = Manual();

        var ex = Assert.Throws<DomainException>(() =>
            task.Update(EditOf(task) with { Title = new string('a', TaskItem.TitleMaxLength + 1) }, UserId, Today));

        Assert.Equal(TaskItem.TitleTooLongMessage, ex.Message);
    }

    [Fact]
    public void DescriptionOrCancelReasonTooLong_ThrowsTheValidatorMessage()
    {
        var task = Manual();

        var description = Assert.Throws<DomainException>(() =>
            task.Update(EditOf(task) with { Description = new string('a', TaskItem.DescriptionMaxLength + 1) }, UserId, Today));
        var reason = Assert.Throws<DomainException>(() =>
            task.Cancel(new string('a', TaskItem.CancelReasonMaxLength + 1), UserId, Now));

        Assert.Equal(TaskItem.DescriptionTooLongMessage, description.Message);
        Assert.Equal(TaskItem.CancelReasonTooLongMessage, reason.Message);
        Assert.Equal(TaskItemStatus.Open, task.Status);
    }

    [Fact]
    public void CreateSystem_ManualKindOrRoomWithoutProperty_IsAProgrammingError()
    {
        Assert.Throws<InvalidOperationException>(() => SystemTask(Details() with { Kind = TaskKinds.Manual }));
        Assert.Throws<InvalidOperationException>(() => SystemTask(Details() with { PropertyId = null }));
    }

    [Fact]
    public void Refresh_WithTheDetailsOfAnotherTask_IsAProgrammingError()
    {
        Assert.Throws<InvalidOperationException>(() => SystemTask().Refresh(Details() with { SourceKey = "another" }));
        Assert.Throws<InvalidOperationException>(() => Manual().Refresh(Details()));
    }

    [Fact]
    public void Complete_Manual_ClosesWithActor()
    {
        var task = Manual();
        task.Update(EditOf(task) with { SnoozedUntil = Today.AddDays(2) }, UserId, Today);

        task.Complete(UserId, Now);

        Assert.Equal((TaskItemStatus.Done, (DateTimeOffset?)Now, (Guid?)UserId), (task.Status, task.ClosedAt, task.ClosedBy));
        Assert.Null(task.SnoozedUntil);
        Assert.Equal(2, task.StatusHistories.Count);
    }

    [Fact]
    public void Complete_System_ThrowsConflict()
    {
        var task = SystemTask();

        var ex = Assert.Throws<DomainException>(() => task.Complete(UserId, Now));

        Assert.Equal((DomainErrorKind.Conflict, TaskItem.SystemCloseMessage), (ex.Kind, ex.Message));
    }

    [Fact]
    public void Cancel_BlankReason_Throws()
    {
        var task = Manual();

        var ex = Assert.Throws<DomainException>(() => task.Cancel("  ", UserId, Now));

        Assert.Equal(TaskItem.CancelReasonRequiredMessage, ex.Message);
    }

    [Fact]
    public void Closed_RejectsEverything()
    {
        var task = Manual();
        task.Cancel("Not needed", UserId, Now);

        Assert.Equal(TaskItemStatus.Cancelled, task.Status);
        Assert.Equal(DomainErrorKind.Conflict, Assert.Throws<DomainException>(() => task.Update(EditOf(task), UserId, Today)).Kind);
        Assert.Equal(DomainErrorKind.Conflict, Assert.Throws<DomainException>(() => task.Complete(UserId, Now)).Kind);
    }

    [Fact]
    public void Resolve_System_ClosesWithoutActor()
    {
        var task = SystemTask();
        task.Start(UserId, Now);

        task.Resolve(Now);

        Assert.Equal((TaskItemStatus.Resolved, (DateTimeOffset?)Now), (task.Status, task.ClosedAt));
        Assert.Null(task.ClosedBy);
        Assert.Null(task.StatusHistories.Last().ChangedBy);
    }

    [Fact]
    public void Resolve_Manual_IsAProgrammingError()
    {
        Assert.Throws<InvalidOperationException>(() => Manual().Resolve(Now));
    }

    [Fact]
    public void CreateManual_AssignedToSomebodyElse_RaisesTaskAssigned()
    {
        var assigneeId = Guid.NewGuid();

        var task = TaskItem.CreateManual(
            OrganizationId, null, null, "Fix the door", null, TaskPriority.Normal, null, assigneeId, UserId, Now);

        Assert.Equal(new TaskAssigned(task, assigneeId), Assert.Single(task.PullDomainEvents()));
    }

    [Fact]
    public void CreateManual_ForOneself_RaisesNothing()
    {
        var task = TaskItem.CreateManual(
            OrganizationId, null, null, "Fix the door", null, TaskPriority.Normal, null, UserId, UserId, Now);

        Assert.Empty(task.PullDomainEvents());
    }

    [Fact]
    public void Update_RaisesTaskAssignedOnlyWhenTheAssigneeChanges()
    {
        var task = SystemTask();
        var assigneeId = Guid.NewGuid();

        task.Update(EditOf(task) with { AssigneeId = assigneeId }, UserId, Today);
        Assert.Equal(new TaskAssigned(task, assigneeId), Assert.Single(task.PullDomainEvents()));

        task.Update(EditOf(task) with { Priority = TaskPriority.Low }, UserId, Today);
        task.Update(EditOf(task) with { AssigneeId = null }, UserId, Today);
        task.Update(EditOf(task) with { AssigneeId = UserId }, UserId, Today);
        Assert.Empty(task.PullDomainEvents());
    }
}
