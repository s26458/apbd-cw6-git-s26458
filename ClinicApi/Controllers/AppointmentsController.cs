using ClinicApi.DTOs;
using ClinicApi.Services;
using Microsoft.AspNetCore.Mvc;

namespace ClinicApi.Controllers;

[ApiController]
[Route("api/appointments")]
public class AppointmentsController : ControllerBase
{
    private readonly AppointmentService _appointmentService;

    public AppointmentsController(AppointmentService appointmentService)
    {
        _appointmentService = appointmentService;
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<AppointmentListDto>>> GetAppointments(
        [FromQuery] string? status,
        [FromQuery] string? patientLastName)
    {
        var appointments = await _appointmentService.GetAppointmentsAsync(status, patientLastName);
        return Ok(appointments);
    }

    [HttpGet("{idAppointment:int}")]
    public async Task<ActionResult<AppointmentDetailsDto>> GetAppointment(int idAppointment)
    {
        var appointment = await _appointmentService.GetAppointmentByIdAsync(idAppointment);
        if (appointment is null)
        {
            return NotFound(new ErrorResponseDto { Message = $"Appointment with id {idAppointment} was not found." });
        }

        return Ok(appointment);
    }

    [HttpPost]
    public async Task<ActionResult<AppointmentDetailsDto>> CreateAppointment(
        [FromBody] CreateAppointmentRequestDto request)
    {
        var result = await _appointmentService.CreateAppointmentAsync(request);

        if (result.ErrorType == "BadRequest")
        {
            return BadRequest(new ErrorResponseDto { Message = result.ErrorMessage! });
        }

        if (result.ErrorType == "Conflict")
        {
            return Conflict(new ErrorResponseDto { Message = result.ErrorMessage! });
        }

        return CreatedAtAction(
            nameof(GetAppointment),
            new { idAppointment = result.Appointment!.IdAppointment },
            result.Appointment);
    }

    [HttpPut("{idAppointment:int}")]
    public async Task<ActionResult<AppointmentDetailsDto>> UpdateAppointment(
        int idAppointment,
        [FromBody] UpdateAppointmentRequestDto request)
    {
        var result = await _appointmentService.UpdateAppointmentAsync(idAppointment, request);

        if (result.ErrorType == "NotFound")
        {
            return NotFound(new ErrorResponseDto { Message = result.ErrorMessage! });
        }

        if (result.ErrorType == "BadRequest")
        {
            return BadRequest(new ErrorResponseDto { Message = result.ErrorMessage! });
        }

        if (result.ErrorType == "Conflict")
        {
            return Conflict(new ErrorResponseDto { Message = result.ErrorMessage! });
        }

        return Ok(result.Appointment);
    }

    [HttpDelete("{idAppointment:int}")]
    public async Task<IActionResult> DeleteAppointment(int idAppointment)
    {
        var result = await _appointmentService.DeleteAppointmentAsync(idAppointment);

        if (result.ErrorType == "NotFound")
        {
            return NotFound(new ErrorResponseDto { Message = result.ErrorMessage! });
        }

        if (result.ErrorType == "Conflict")
        {
            return Conflict(new ErrorResponseDto { Message = result.ErrorMessage! });
        }

        return NoContent();
    }
}
