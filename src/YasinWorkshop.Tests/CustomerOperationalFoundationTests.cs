using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Tests;

public sealed class CustomerOperationalFoundationTests
{
    [Fact]
    public async Task CreateCustomer_StoresCustomerAndRejectsDuplicateName()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var service = new CustomerOperationalService(dbContext);

        var created = await service.CreateCustomerAsync(new CreateCustomerRequest
        {
            Name = "Al Noor Textile",
            ContactName = "Ahmed",
            Phone = "0500000000",
            RelationshipType = "Wholesale",
            Status = "Active",
            Notes = "Preferred customer"
        });

        Assert.True(created.IsSuccess);
        Assert.NotNull(created.Customer);
        Assert.Equal("Al Noor Textile", created.Customer!.Name);

        var duplicate = await service.CreateCustomerAsync(new CreateCustomerRequest
        {
            Name = "Al Noor Textile",
            ContactName = "Another",
            Phone = "0555555555",
            RelationshipType = "Retail",
            Status = "Active"
        });

        Assert.False(duplicate.IsSuccess);
        Assert.Contains("already exists", duplicate.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SetMonthlyPrice_RejectsDuplicateYearMonthAndTracksCurrentPrice()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var service = new CustomerOperationalService(dbContext);

        var customer = await service.CreateCustomerAsync(new CreateCustomerRequest
        {
            Name = "Yasin Fashion",
            ContactName = "Yasin",
            Phone = "0550000000",
            RelationshipType = "Wholesale",
            Status = "Active"
        });

        Assert.True(customer.IsSuccess);

        var firstPrice = await service.SetMonthlyPriceAsync(customer.Customer!.Id, 2026, 11, 1500m, "SAR");
        var duplicatePrice = await service.SetMonthlyPriceAsync(customer.Customer.Id, 2026, 11, 1700m, "SAR");
        var currentPrice = await service.GetCurrentMonthlyPriceAsync(customer.Customer.Id, 2026, 11);

        Assert.True(firstPrice.IsSuccess);
        Assert.False(duplicatePrice.IsSuccess);
        Assert.NotNull(currentPrice);
        Assert.Equal(1500m, currentPrice!.MonthlyRate);
        Assert.Equal("SAR", currentPrice.Currency);
    }

    [Fact]
    public async Task CustomerStatement_UsesMonthlyPriceAndExistingFinancialPostingsOnly()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerService = new CustomerOperationalService(dbContext);
        var customer = await customerService.CreateCustomerAsync(new CreateCustomerRequest
        {
            Name = "Statement Customer",
            Phone = "0500000001",
            RelationshipType = "Wholesale",
            Status = "Active"
        });
        Assert.True(customer.IsSuccess);

        await customerService.SetMonthlyPriceAsync(customer.Customer!.Id, 2026, 11, 1500m, "SAR");
        dbContext.FinancialPostings.AddRange(
            new FinancialPosting
            {
                Id = Guid.NewGuid(),
                PostingType = "CustomerCharge",
                SourceType = "Customer",
                SourceReference = customer.Customer.Id.ToString("D"),
                OperationDate = new DateTime(2026, 11, 5),
                Year = 2026,
                Month = 11,
                Amount = 100m,
                Direction = "Debit",
                Status = "Posted",
                CreatedAt = DateTime.UtcNow
            },
            new FinancialPosting
            {
                Id = Guid.NewGuid(),
                PostingType = "CustomerPayment",
                SourceType = "Customer",
                SourceReference = customer.Customer.Id.ToString("D"),
                OperationDate = new DateTime(2026, 11, 6),
                Year = 2026,
                Month = 11,
                Amount = 40m,
                Direction = "Credit",
                Status = "Posted",
                CreatedAt = DateTime.UtcNow
            });
        await dbContext.SaveChangesAsync();

        var statementService = new StatementOperationalService(dbContext);
        var statement = await statementService.GetCustomerStatementAsync(customer.Customer.Id, 2026, 11);

        Assert.NotNull(statement);
        Assert.True(statement!.HasFinancialLedger);
        Assert.Equal(1500m, statement.MonthlyRate);
        Assert.Equal(100m, statement.TotalDebits);
        Assert.Equal(40m, statement.TotalCredits);
        Assert.Equal(60m, statement.DerivedBalance);
        Assert.Equal(2, statement.EntryCount);
    }
}
