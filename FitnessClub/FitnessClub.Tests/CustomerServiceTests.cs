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
    }

    [Theory]
    [InlineData("", "123")]
    [InlineData("Иванов", " ")]
    public void Create_WithEmptyFields_Throws(string name, string phone)
    {
        var service = Create();
        Assert.Throws<ArgumentException>(() => service.Create(new CreateCustomerRequest(name, phone, new DateTime(1990, 1, 1))));
    }

    [Fact]
    public void Create_WithFutureBirthDate_Throws()
    {
        var service = Create();
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            service.Create(new CreateCustomerRequest("Иванов", "1", DateTime.Today.AddDays(1))));
    }

    [Fact]
    public void Search_ByNameOrPhone_FindsCustomer()
    {
        var service = Create();
        service.Create(new CreateCustomerRequest("Петрова Анна", "+7 911 222-33-44", new DateTime(1999, 1, 1)));
        service.Create(new CreateCustomerRequest("Сидоров Максим", "+7 922 333-44-55", new DateTime(1988, 1, 1)));

        Assert.Single(service.Search("анна"));
        Assert.Single(service.Search("922"));
        Assert.Equal(2, service.Search().Count);
    }

    [Fact]
    public void UpdateAndDelete_ExistingCustomer_Work()
    {
        var service = Create();
        var c = service.Create(new CreateCustomerRequest("Старое Имя", "1", new DateTime(1990, 1, 1)));

        var updated = service.Update(c.Id, new CreateCustomerRequest("Новое Имя", "2", new DateTime(1990, 1, 1)));
        Assert.Equal("Новое Имя", updated!.FullName);
        Assert.True(service.Delete(c.Id));
        Assert.False(service.Delete(c.Id));
        Assert.Null(service.Update(c.Id, new CreateCustomerRequest("X", "1", new DateTime(1990, 1, 1))));
    }
}
