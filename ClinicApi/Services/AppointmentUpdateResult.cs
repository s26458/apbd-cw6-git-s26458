using ClinicApi.DTOs;

namespace ClinicApi.Services;

public sealed class AppointmentUpdateResult
{
    public string? ErrorType { get; init; }
    public string? ErrorMessage { get; init; }
    public AppointmentDetailsDto? Appointment { get; init; }
}
