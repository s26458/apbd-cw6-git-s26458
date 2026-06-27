using System.Data;
using ClinicApi.DTOs;
using Microsoft.Data.SqlClient;

namespace ClinicApi.Services;

public class AppointmentService
{
    private readonly string _connectionString;

    public AppointmentService(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
    }

    public async Task<List<AppointmentListDto>> GetAppointmentsAsync(string? status, string? patientLastName)
    {
        var appointments = new List<AppointmentListDto>();

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand("""
            SELECT
                a.IdAppointment,
                a.AppointmentDate,
                a.Status,
                a.Reason,
                p.FirstName + N' ' + p.LastName AS PatientFullName,
                p.Email AS PatientEmail
            FROM dbo.Appointments a
            JOIN dbo.Patients p ON p.IdPatient = a.IdPatient
            WHERE (@Status IS NULL OR a.Status = @Status)
              AND (@PatientLastName IS NULL OR p.LastName = @PatientLastName)
            ORDER BY a.AppointmentDate;
            """, connection);

        command.Parameters.Add("@Status", SqlDbType.NVarChar, 30).Value =
            string.IsNullOrWhiteSpace(status) ? DBNull.Value : status;
        command.Parameters.Add("@PatientLastName", SqlDbType.NVarChar, 80).Value =
            string.IsNullOrWhiteSpace(patientLastName) ? DBNull.Value : patientLastName;

        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            appointments.Add(new AppointmentListDto
            {
                IdAppointment = reader.GetInt32(reader.GetOrdinal("IdAppointment")),
                AppointmentDate = reader.GetDateTime(reader.GetOrdinal("AppointmentDate")),
                Status = reader.GetString(reader.GetOrdinal("Status")),
                Reason = reader.GetString(reader.GetOrdinal("Reason")),
                PatientFullName = reader.GetString(reader.GetOrdinal("PatientFullName")),
                PatientEmail = reader.GetString(reader.GetOrdinal("PatientEmail"))
            });
        }

        return appointments;
    }

    public async Task<AppointmentDetailsDto?> GetAppointmentByIdAsync(int idAppointment)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand("""
            SELECT
                a.IdAppointment,
                a.AppointmentDate,
                a.Status,
                a.Reason,
                a.InternalNotes,
                a.CreatedAt,
                a.IdPatient,
                p.FirstName + N' ' + p.LastName AS PatientFullName,
                p.Email AS PatientEmail,
                p.PhoneNumber AS PatientPhoneNumber,
                a.IdDoctor,
                d.FirstName + N' ' + d.LastName AS DoctorFullName,
                d.LicenseNumber AS DoctorLicenseNumber,
                s.Name AS SpecializationName
            FROM dbo.Appointments a
            JOIN dbo.Patients p ON p.IdPatient = a.IdPatient
            JOIN dbo.Doctors d ON d.IdDoctor = a.IdDoctor
            JOIN dbo.Specializations s ON s.IdSpecialization = d.IdSpecialization
            WHERE a.IdAppointment = @IdAppointment;
            """, connection);

        command.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;

        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return null;
        }

        var internalNotesOrdinal = reader.GetOrdinal("InternalNotes");

        return new AppointmentDetailsDto
        {
            IdAppointment = reader.GetInt32(reader.GetOrdinal("IdAppointment")),
            AppointmentDate = reader.GetDateTime(reader.GetOrdinal("AppointmentDate")),
            Status = reader.GetString(reader.GetOrdinal("Status")),
            Reason = reader.GetString(reader.GetOrdinal("Reason")),
            InternalNotes = reader.IsDBNull(internalNotesOrdinal) ? null : reader.GetString(internalNotesOrdinal),
            CreatedAt = reader.GetDateTime(reader.GetOrdinal("CreatedAt")),
            IdPatient = reader.GetInt32(reader.GetOrdinal("IdPatient")),
            PatientFullName = reader.GetString(reader.GetOrdinal("PatientFullName")),
            PatientEmail = reader.GetString(reader.GetOrdinal("PatientEmail")),
            PatientPhoneNumber = reader.GetString(reader.GetOrdinal("PatientPhoneNumber")),
            IdDoctor = reader.GetInt32(reader.GetOrdinal("IdDoctor")),
            DoctorFullName = reader.GetString(reader.GetOrdinal("DoctorFullName")),
            DoctorLicenseNumber = reader.GetString(reader.GetOrdinal("DoctorLicenseNumber")),
            SpecializationName = reader.GetString(reader.GetOrdinal("SpecializationName"))
        };
    }

    public async Task<AppointmentCreateResult> CreateAppointmentAsync(CreateAppointmentRequestDto request)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return new AppointmentCreateResult
            {
                ErrorType = "BadRequest",
                ErrorMessage = "Reason is required."
            };
        }

        if (request.Reason.Length > 250)
        {
            return new AppointmentCreateResult
            {
                ErrorType = "BadRequest",
                ErrorMessage = "Reason cannot exceed 250 characters."
            };
        }

        if (request.AppointmentDate < DateTime.UtcNow)
        {
            return new AppointmentCreateResult
            {
                ErrorType = "BadRequest",
                ErrorMessage = "Appointment date cannot be in the past."
            };
        }

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        var patientActive = await IsPatientActiveAsync(connection, request.IdPatient);
        if (patientActive is false)
        {
            return new AppointmentCreateResult
            {
                ErrorType = "BadRequest",
                ErrorMessage = $"Patient with id {request.IdPatient} does not exist or is not active."
            };
        }

        var doctorActive = await IsDoctorActiveAsync(connection, request.IdDoctor);
        if (doctorActive is false)
        {
            return new AppointmentCreateResult
            {
                ErrorType = "BadRequest",
                ErrorMessage = $"Doctor with id {request.IdDoctor} does not exist or is not active."
            };
        }

        if (await HasDoctorScheduleConflictAsync(connection, request.IdDoctor, request.AppointmentDate))
        {
            return new AppointmentCreateResult
            {
                ErrorType = "Conflict",
                ErrorMessage = "The doctor already has a scheduled appointment at this time."
            };
        }

        await using var insertCommand = new SqlCommand("""
            INSERT INTO dbo.Appointments (IdPatient, IdDoctor, AppointmentDate, Status, Reason)
            OUTPUT INSERTED.IdAppointment
            VALUES (@IdPatient, @IdDoctor, @AppointmentDate, N'Scheduled', @Reason);
            """, connection);

        insertCommand.Parameters.Add("@IdPatient", SqlDbType.Int).Value = request.IdPatient;
        insertCommand.Parameters.Add("@IdDoctor", SqlDbType.Int).Value = request.IdDoctor;
        insertCommand.Parameters.Add("@AppointmentDate", SqlDbType.DateTime2).Value = request.AppointmentDate;
        insertCommand.Parameters.Add("@Reason", SqlDbType.NVarChar, 250).Value = request.Reason;

        var newId = (int)(await insertCommand.ExecuteScalarAsync() ?? throw new InvalidOperationException("Failed to create appointment."));

        var appointment = await GetAppointmentByIdAsync(newId);
        return new AppointmentCreateResult { Appointment = appointment };
    }

    public async Task<AppointmentUpdateResult> UpdateAppointmentAsync(
        int idAppointment,
        UpdateAppointmentRequestDto request)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return new AppointmentUpdateResult
            {
                ErrorType = "BadRequest",
                ErrorMessage = "Reason is required."
            };
        }

        if (request.Reason.Length > 250)
        {
            return new AppointmentUpdateResult
            {
                ErrorType = "BadRequest",
                ErrorMessage = "Reason cannot exceed 250 characters."
            };
        }

        if (!IsValidStatus(request.Status))
        {
            return new AppointmentUpdateResult
            {
                ErrorType = "BadRequest",
                ErrorMessage = "Status must be one of: Scheduled, Completed, Cancelled."
            };
        }

        if (request.InternalNotes?.Length > 500)
        {
            return new AppointmentUpdateResult
            {
                ErrorType = "BadRequest",
                ErrorMessage = "Internal notes cannot exceed 500 characters."
            };
        }

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        var existing = await GetAppointmentCoreAsync(connection, idAppointment);
        if (existing is null)
        {
            return new AppointmentUpdateResult
            {
                ErrorType = "NotFound",
                ErrorMessage = $"Appointment with id {idAppointment} was not found."
            };
        }

        if (existing.Value.Status == "Completed" && existing.Value.AppointmentDate != request.AppointmentDate)
        {
            return new AppointmentUpdateResult
            {
                ErrorType = "BadRequest",
                ErrorMessage = "Cannot change the appointment date of a completed appointment."
            };
        }

        var patientActive = await IsPatientActiveAsync(connection, request.IdPatient);
        if (patientActive is false)
        {
            return new AppointmentUpdateResult
            {
                ErrorType = "BadRequest",
                ErrorMessage = $"Patient with id {request.IdPatient} does not exist or is not active."
            };
        }

        var doctorActive = await IsDoctorActiveAsync(connection, request.IdDoctor);
        if (doctorActive is false)
        {
            return new AppointmentUpdateResult
            {
                ErrorType = "BadRequest",
                ErrorMessage = $"Doctor with id {request.IdDoctor} does not exist or is not active."
            };
        }

        if (request.Status == "Scheduled"
            && await HasDoctorScheduleConflictAsync(connection, request.IdDoctor, request.AppointmentDate, idAppointment))
        {
            return new AppointmentUpdateResult
            {
                ErrorType = "Conflict",
                ErrorMessage = "The doctor already has a scheduled appointment at this time."
            };
        }

        await using var updateCommand = new SqlCommand("""
            UPDATE dbo.Appointments
            SET IdPatient = @IdPatient,
                IdDoctor = @IdDoctor,
                AppointmentDate = @AppointmentDate,
                Status = @Status,
                Reason = @Reason,
                InternalNotes = @InternalNotes
            WHERE IdAppointment = @IdAppointment;
            """, connection);

        updateCommand.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;
        updateCommand.Parameters.Add("@IdPatient", SqlDbType.Int).Value = request.IdPatient;
        updateCommand.Parameters.Add("@IdDoctor", SqlDbType.Int).Value = request.IdDoctor;
        updateCommand.Parameters.Add("@AppointmentDate", SqlDbType.DateTime2).Value = request.AppointmentDate;
        updateCommand.Parameters.Add("@Status", SqlDbType.NVarChar, 30).Value = request.Status;
        updateCommand.Parameters.Add("@Reason", SqlDbType.NVarChar, 250).Value = request.Reason;
        updateCommand.Parameters.Add("@InternalNotes", SqlDbType.NVarChar, 500).Value =
            string.IsNullOrWhiteSpace(request.InternalNotes) ? DBNull.Value : request.InternalNotes;

        await updateCommand.ExecuteNonQueryAsync();

        var appointment = await GetAppointmentByIdAsync(idAppointment);
        return new AppointmentUpdateResult { Appointment = appointment };
    }

    public async Task<AppointmentDeleteResult> DeleteAppointmentAsync(int idAppointment)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        var existing = await GetAppointmentCoreAsync(connection, idAppointment);
        if (existing is null)
        {
            return new AppointmentDeleteResult
            {
                ErrorType = "NotFound",
                ErrorMessage = $"Appointment with id {idAppointment} was not found."
            };
        }

        if (existing.Value.Status == "Completed")
        {
            return new AppointmentDeleteResult
            {
                ErrorType = "Conflict",
                ErrorMessage = "Completed appointments cannot be deleted."
            };
        }

        await using var deleteCommand = new SqlCommand("""
            DELETE FROM dbo.Appointments
            WHERE IdAppointment = @IdAppointment;
            """, connection);

        deleteCommand.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;
        await deleteCommand.ExecuteNonQueryAsync();

        return new AppointmentDeleteResult();
    }

    private static bool IsValidStatus(string status) =>
        status is "Scheduled" or "Completed" or "Cancelled";

    private static async Task<(string Status, DateTime AppointmentDate)?> GetAppointmentCoreAsync(
        SqlConnection connection,
        int idAppointment)
    {
        await using var command = new SqlCommand("""
            SELECT Status, AppointmentDate
            FROM dbo.Appointments
            WHERE IdAppointment = @IdAppointment;
            """, connection);

        command.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;

        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return null;
        }

        return (
            reader.GetString(reader.GetOrdinal("Status")),
            reader.GetDateTime(reader.GetOrdinal("AppointmentDate")));
    }

    private static async Task<bool?> IsPatientActiveAsync(SqlConnection connection, int idPatient)
    {
        await using var command = new SqlCommand("""
            SELECT IsActive
            FROM dbo.Patients
            WHERE IdPatient = @IdPatient;
            """, connection);

        command.Parameters.Add("@IdPatient", SqlDbType.Int).Value = idPatient;

        var result = await command.ExecuteScalarAsync();
        if (result is null)
        {
            return false;
        }

        return (bool)result;
    }

    private static async Task<bool?> IsDoctorActiveAsync(SqlConnection connection, int idDoctor)
    {
        await using var command = new SqlCommand("""
            SELECT IsActive
            FROM dbo.Doctors
            WHERE IdDoctor = @IdDoctor;
            """, connection);

        command.Parameters.Add("@IdDoctor", SqlDbType.Int).Value = idDoctor;

        var result = await command.ExecuteScalarAsync();
        if (result is null)
        {
            return false;
        }

        return (bool)result;
    }

    private static async Task<bool> HasDoctorScheduleConflictAsync(
        SqlConnection connection,
        int idDoctor,
        DateTime appointmentDate,
        int? excludeAppointmentId = null)
    {
        await using var command = new SqlCommand("""
            SELECT 1
            FROM dbo.Appointments
            WHERE IdDoctor = @IdDoctor
              AND AppointmentDate = @AppointmentDate
              AND Status = N'Scheduled'
              AND (@ExcludeAppointmentId IS NULL OR IdAppointment <> @ExcludeAppointmentId);
            """, connection);

        command.Parameters.Add("@IdDoctor", SqlDbType.Int).Value = idDoctor;
        command.Parameters.Add("@AppointmentDate", SqlDbType.DateTime2).Value = appointmentDate;
        command.Parameters.Add("@ExcludeAppointmentId", SqlDbType.Int).Value =
            excludeAppointmentId.HasValue ? excludeAppointmentId.Value : DBNull.Value;

        var result = await command.ExecuteScalarAsync();
        return result is not null;
    }
}
