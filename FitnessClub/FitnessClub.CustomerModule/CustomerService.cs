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

        var customer = new CustomerDto(request.RequestId is { } key && key != Guid.Empty ? key : Guid.NewGuid(), request.FullName.Trim(), request.Phone.Trim(), request.BirthDate.Date);
        customer = _repository.SaveCustomer(customer, create: true);
        _logger.LogInformation("Клиент {CustomerId} создан", customer.Id);
        return customer;
    }

    public CustomerDto? Update(Guid id, CreateCustomerRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Validate(request.FullName, request.Phone, request.BirthDate);

        if (_repository.GetCustomer(id) is not { } current) return null;
        if (request.Version is null) throw new ArgumentException("Не указана версия карточки. Обновите данные.");
        var updated = current with { FullName = request.FullName.Trim(), Phone = request.Phone.Trim(), BirthDate = request.BirthDate.Date, Version = request.Version.Value };
        return _repository.SaveCustomer(updated, create: false);
    }

    public bool Delete(Guid id) => _repository.DeleteCustomer(id);
    public CustomerDto? GetById(Guid id) => _repository.GetCustomer(id);
    public IReadOnlyList<CustomerDto> Search(string? query = null) => _repository.SearchCustomers(query);

    private static void Validate(string fullName, string phone, DateTime birthDate)
    {
        if (string.IsNullOrWhiteSpace(fullName))
            throw new ArgumentException("ФИО не может быть пустым.", nameof(fullName));
        ClubRules.ValidatePhone(phone);
        if (birthDate == default) throw new ArgumentException("Укажите дату рождения.");
        if (birthDate.Date > ClubRules.Today)
            throw new ArgumentOutOfRangeException(nameof(birthDate), "Дата рождения не может быть в будущем.");
    }
}
