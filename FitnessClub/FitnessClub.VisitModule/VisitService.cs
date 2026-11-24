using System.Diagnostics;
using FitnessClub.Contracts;
using Microsoft.Extensions.Logging;

namespace FitnessClub.VisitModule;

public class VisitService
{
    private readonly IMembershipValidationService _membershipValidator;
    private readonly ILogger<VisitService> _logger;
    private readonly IFitnessRepository _repository;

    public VisitService(IMembershipValidationService membershipValidator, ILogger<VisitService> logger, IFitnessRepository repository)
    {
        ArgumentNullException.ThrowIfNull(membershipValidator);
        ArgumentNullException.ThrowIfNull(logger);
        _membershipValidator = membershipValidator;
        _logger = logger;
        _repository = repository;
    }

    public async Task<RegisterVisitResult> RegisterVisitAsync(
        RegisterVisitRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (request.CustomerId == Guid.Empty || request.MembershipId == Guid.Empty)
            return new RegisterVisitResult(false, FitnessErrorCodes.InvalidRequest, null);

        var validation = await _membershipValidator.CheckValidityAsync(
            new MembershipCheckRequest(request.MembershipId, request.VisitDate),
            cancellationToken);

        if (!validation.IsValid)
            return new RegisterVisitResult(false, validation.ErrorCode, null);
        return await _repository.AddVisitAsync(request, cancellationToken);
    }

    public IReadOnlyList<VisitDto> GetVisits() => _repository.GetVisits();
}
