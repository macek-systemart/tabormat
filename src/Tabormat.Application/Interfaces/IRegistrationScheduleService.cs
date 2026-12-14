namespace Tabormat.Application.Interfaces;

public interface IRegistrationScheduleService
{
    Task<int> ProcessRegistrationSchedulesAsync(CancellationToken cancellationToken = default);
}
