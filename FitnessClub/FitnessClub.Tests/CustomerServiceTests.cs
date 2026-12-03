using FitnessClub.Contracts;
using FitnessClub.CustomerModule;
using Microsoft.Extensions.Logging.Abstractions;

namespace FitnessClub.Tests;

public class CustomerServiceTests
{
    private static CustomerService Create() => new(NullLogger<CustomerService>.Instance, new MemoryRepository());

    [Fact]
    public void Create_WithValidData_ReturnsCustomerAndStoresIt()
    {
        var service = Create();
        var customer = service.Create(new CreateCustomerRequest("  Иванов Иван ", "+7 900 000-00-00", new DateTime(1990, 1, 1)));

        Assert.Equal("Иванов Иван", customer.FullName);
        Assert.Single(service.Search());
        Assert.Single(service.Search("иванов"));
        Assert.Single(service.Search("900"));
    }

    [Fact]
    public void Create_WithInvalidData_Throws()
    {
        var service = Create();
        var birthDate = new DateTime(1990, 1, 1);
        Assert.Throws<ArgumentException>(() => service.Create(new CreateCustomerRequest("", "70000000001", birthDate)));
        Assert.Throws<ArgumentException>(() => service.Create(new CreateCustomerRequest("Иванов", " ", birthDate)));
        Assert.Throws<ArgumentException>(() => service.Create(new CreateCustomerRequest("Иванов", "abc", birthDate)));
        Assert.Throws<ArgumentOutOfRangeException>(() => service.Create(new CreateCustomerRequest("Иванов", "70000000001", ClubRules.Today.AddDays(1))));
    }

    [Fact]
    public void UpdateAndDelete_ExistingCustomer_Work()
    {
        var service = Create();
        var c = service.Create(new CreateCustomerRequest("Старое Имя", "70000000001", new DateTime(1990, 1, 1)));

        var updated = service.Update(c.Id, new CreateCustomerRequest("Новое Имя", "70000000002", new DateTime(1990, 1, 1), Version: c.Version));
        Assert.Equal("Новое Имя", updated!.FullName);
        Assert.True(service.Delete(c.Id));
        Assert.False(service.Delete(c.Id));
        Assert.Null(service.Update(c.Id, new CreateCustomerRequest("X", "70000000001", new DateTime(1990, 1, 1))));
    }
}
