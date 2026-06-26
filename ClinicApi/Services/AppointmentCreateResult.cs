using ClinicApi.DTOs;

namespace ClinicApi.Services;

public sealed class AppointmentCreateResult
{
    public string? ErrorType { get; init; }
    public string? ErrorMessage { get; init; }
    public AppointmentDetailsDto? Appointment { get; init; }
}
