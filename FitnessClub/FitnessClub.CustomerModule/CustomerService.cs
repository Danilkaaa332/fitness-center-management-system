using FitnessClub.Contracts;
using Microsoft.Extensions.Logging;

namespace FitnessClub.CustomerModule;
public class CustomerService
{
    private readonly ILogger<CustomerService> _logger;
    private readonly IFitnessRepository _repository;

    public CustomerService(ILogger<CustomerService> logger, IFitnessRepository repository)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
        _repository = repository;
    }

    public CustomerDto Create(CreateCustomerRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Validate(request.FullName, request.Phone, request.BirthDate);

        var customer = new CustomerDto(Guid.NewGuid(), request.FullName.Trim(), request.Phone.Trim(), request.BirthDate.Date);
        _repository.SaveCustomer(customer, create: true);
        _logger.LogInformation("Клиент {CustomerId} создан", customer.Id);
        return customer;
    }

    public CustomerDto? Update(Guid id, CreateCustomerRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Validate(request.FullName, request.Phone, request.BirthDate);

        if (_repository.GetCustomer(id) is null) return null;
        var updated = new CustomerDto(id, request.FullName.Trim(), request.Phone.Trim(), request.BirthDate.Date);
        return _repository.SaveCustomer(updated, create: false);
    }

    public bool Delete(Guid id) => _repository.DeleteCustomer(id);
    public CustomerDto? GetById(Guid id) => _repository.GetCustomer(id);
    public IReadOnlyList<CustomerDto> Search(string? query = null) => _repository.SearchCustomers(query);

    private static void Validate(string fullName, string phone, DateTime birthDate)
    {
        if (string.IsNullOrWhiteSpace(fullName))
            throw new ArgumentException("ФИО не может быть пустым.", nameof(fullName));
        if (string.IsNullOrWhiteSpace(phone))
            throw new ArgumentException("Телефон не может быть пустым.", nameof(phone));
        if (birthDate.Date > DateTime.Today)
            throw new ArgumentOutOfRangeException(nameof(birthDate), "Дата рождения не может быть в будущем.");
    }
}
