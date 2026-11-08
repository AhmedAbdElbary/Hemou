using Mediator;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Application.Tests;

public sealed class UnitOfWorkDomainEventDispatchTests
{
    [Fact]
    public async Task TransactionalCommand_DispatchesDomainEventPostCommit_AfterSaveChanges()
    {
        await using var provider = BuildServiceProvider();
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var recorder = scope.ServiceProvider.GetRequiredService<DomainEventRecorder>();

        var result = await mediator.Send(new TestTransactionalCommand("doc-1"));

        Assert.Equal("doc-1", result);
        var entry = Assert.Single(recorder.Received);
        var domainEvent = Assert.IsType<TestDomainEvent>(entry.Event);
        Assert.Equal("doc-1", domainEvent.Payload);
        Assert.Equal(1, entry.SaveChangesCountAtDispatch);
    }

    [Fact]
    public async Task TransactionalCommand_WhenHandlerThrows_DoesNotSaveOrDispatchDomainEvents()
    {
        await using var provider = BuildServiceProvider();
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var uow = scope.ServiceProvider.GetRequiredService<FakeUnitOfWork>();
        var recorder = scope.ServiceProvider.GetRequiredService<DomainEventRecorder>();

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await mediator.Send(new TestTransactionalCommand("doc-fail", ThrowInHandler: true)));

        Assert.Equal(1, uow.BeginCount);
        Assert.Equal(0, uow.SaveChangesCount);
        Assert.Equal(0, uow.CommitCount);
        Assert.Equal(1, uow.RollbackCount);
        Assert.Empty(recorder.Received);
    }

    [Fact]
    public async Task TransactionalCommand_WhenSaveChangesThrows_DoesNotDispatchDomainEvents()
    {
        await using var provider = BuildServiceProvider();
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var uow = scope.ServiceProvider.GetRequiredService<FakeUnitOfWork>();
        uow.ThrowOnSaveChanges = true;
        var recorder = scope.ServiceProvider.GetRequiredService<DomainEventRecorder>();

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await mediator.Send(new TestTransactionalCommand("doc-save-fail")));

        Assert.Equal(1, uow.BeginCount);
        Assert.Equal(0, uow.CommitCount);
        Assert.Equal(1, uow.RollbackCount);
        Assert.Empty(recorder.Received);
    }

    private static ServiceProvider BuildServiceProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMediator(o => o.ServiceLifetime = ServiceLifetime.Scoped);
        services.AddHemouApplication();

        services.AddScoped<FakeUnitOfWork>();
        services.AddScoped<Hemou.Application.Common.IUnitOfWork>(sp => sp.GetRequiredService<FakeUnitOfWork>());
        services.AddScoped<DomainEventRecorder>();

        return services.BuildServiceProvider();
    }
}
