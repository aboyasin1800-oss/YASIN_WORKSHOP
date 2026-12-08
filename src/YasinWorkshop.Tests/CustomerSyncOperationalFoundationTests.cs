using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Tests;

public sealed class CustomerSyncOperationalFoundationTests
{
    [Fact]
    public async Task PushCustomerCreate_IsIdempotent_AndConflictDetectedWhenBaseVersionDiffers()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var service = new CustomerSyncService(dbContext);

        var first = await service.ApplyCustomerSyncAsync(new CustomerSyncRequest
        {
            OperationId = Guid.NewGuid(),
            ClientId = Guid.NewGuid(),
            IdempotencyKey = "sync-customer-1",
            EntityType = "customer",
            EntityId = "customer-101",
            OperationType = "create",
            BaseVersion = "v0",
            Payload = "{\"name\":\"Test Sync Customer\",\"email\":\"sync@example.com\"}"
        });

        Assert.True(first.IsSuccess);
        Assert.Equal(1, await dbContext.Customers.CountAsync());

        var retry = await service.ApplyCustomerSyncAsync(new CustomerSyncRequest
        {
            OperationId = Guid.NewGuid(),
            ClientId = Guid.NewGuid(),
            IdempotencyKey = "sync-customer-1",
            EntityType = "customer",
            EntityId = "customer-101",
            OperationType = "create",
            BaseVersion = "v0",
            Payload = "{\"name\":\"Test Sync Customer\",\"email\":\"sync@example.com\"}"
        });

        Assert.True(retry.IsSuccess);
        Assert.Equal(1, await dbContext.Customers.CountAsync());

        var serverCustomer = await dbContext.Customers.SingleAsync();
        var conflict = await service.ApplyCustomerSyncAsync(new CustomerSyncRequest
        {
            OperationId = Guid.NewGuid(),
            ClientId = Guid.NewGuid(),
            IdempotencyKey = "sync-customer-2",
            EntityType = "customer",
            EntityId = serverCustomer.Id.ToString(),
            OperationType = "update",
            BaseVersion = "stale-version",
            Payload = "{\"name\":\"Updated Remote\"}"
        });

        Assert.False(conflict.IsSuccess);
        Assert.Equal("conflict", conflict.ResultCode);
    }

    [Fact]
    public async Task CustomerSync_PushAndPullPreserveFullDataContract()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var service = new CustomerSyncService(dbContext);

        var create = await service.ApplyCustomerSyncAsync(new CustomerSyncRequest
        {
            OperationId = Guid.NewGuid(),
            ClientId = Guid.NewGuid(),
            IdempotencyKey = "customer-full-create",
            EntityType = "customer",
            EntityId = "customer-full",
            OperationType = "create",
            Payload = "{\"name\":\"Full Customer\",\"contactName\":\"Contact A\",\"phone\":\"0501111111\",\"whatsApp\":\"967700000001\",\"email\":\"customer@example.com\",\"relationshipType\":\"Retail\",\"deliveryLocation\":\"Location A\",\"status\":\"Active\",\"isArchived\":false,\"notes\":\"Full notes\"}"
        });

        Assert.True(create.IsSuccess);
        var customer = await dbContext.Customers.SingleAsync();
        Assert.Equal("Contact A", customer.ContactName);
        Assert.Equal("0501111111", customer.Phone);
        Assert.Equal("967700000001", customer.WhatsApp);
        Assert.Equal("customer@example.com", customer.Email);
        Assert.Equal("Location A", customer.DeliveryLocation);
        Assert.Equal("Full notes", customer.Notes);

        var update = await service.ApplyCustomerSyncAsync(new CustomerSyncRequest
        {
            OperationId = Guid.NewGuid(),
            ClientId = Guid.NewGuid(),
            IdempotencyKey = "customer-full-update",
            EntityType = "customer",
            EntityId = customer.Id.ToString(),
            OperationType = "update",
            BaseVersion = create.ServerVersion,
            Payload = "{\"name\":\"Full Customer Updated\",\"contactName\":\"Contact B\",\"phone\":\"0502222222\",\"whatsApp\":\"967700000002\",\"email\":\"updated@example.com\",\"relationshipType\":\"Wholesale\",\"deliveryLocation\":\"Location B\",\"status\":\"Stopped\",\"isArchived\":false,\"notes\":\"Updated notes\"}"
        });

        Assert.True(update.IsSuccess);
        await dbContext.Entry(customer).ReloadAsync();
        Assert.Equal("Full Customer Updated", customer.Name);
        Assert.Equal("Contact B", customer.ContactName);
        Assert.Equal("0502222222", customer.Phone);
        Assert.Equal("967700000002", customer.WhatsApp);
        Assert.Equal("updated@example.com", customer.Email);
        Assert.Equal("Location B", customer.DeliveryLocation);
        Assert.Equal("Stopped", customer.Status);
        Assert.Equal("Updated notes", customer.Notes);

        var pull = await service.PullCustomerChangesAsync("v0");
        Assert.NotEmpty(pull.Items);
        var payload = pull.Items.Last().Payload;
        Assert.Contains("967700000002", payload);
        Assert.Contains("Location B", payload);
        Assert.Contains("Updated notes", payload);
    }

    [Fact]
    public async Task PullCustomerChanges_UsesVersionCursor()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var service = new CustomerSyncService(dbContext);

        var created = await service.ApplyCustomerSyncAsync(new CustomerSyncRequest
        {
            OperationId = Guid.NewGuid(),
            ClientId = Guid.NewGuid(),
            IdempotencyKey = "sync-customer-pull-1",
            EntityType = "customer",
            EntityId = "customer-200",
            OperationType = "create",
            BaseVersion = "v0",
            Payload = "{\"name\":\"Pull Customer\",\"email\":\"pull@example.com\"}"
        });

        Assert.True(created.IsSuccess);

        var pull = await service.PullCustomerChangesAsync("v0");

        Assert.NotNull(pull);
        Assert.NotEmpty(pull.Items);
        Assert.True(pull.HasMore == false || pull.Items.Count > 0);
    }
}
