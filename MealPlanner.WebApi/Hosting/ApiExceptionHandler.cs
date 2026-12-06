using MealPlanner.Application;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MealPlanner.WebApi.Hosting;

public sealed class ApiExceptionHandler(IProblemDetailsService problems) : IExceptionHandler
{
    internal static (int Status, string Title) Describe(Exception error)
    {
        var pg = error.GetBaseException() as PostgresException;
        return error switch
        {
            PlannerException e => (e.Status, e.Message),
            DbUpdateConcurrencyException => (409, "Another request changed this resource. Reload its version."),
            _ when pg?.SqlState == PostgresErrorCodes.ExclusionViolation => (409, "Published meal plans cannot overlap."),
            _ when pg?.SqlState is PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.RestrictViolation => (409, "A referenced record is missing or still in use."),
            _ when pg?.SqlState is PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected
                => (409, "Another operation conflicts with this change. Reload and retry."),
            _ when pg?.SqlState == PostgresErrorCodes.CheckViolation => (400, "A database validation constraint was violated."),
            BadHttpRequestException e => (e.StatusCode, "Invalid request."),
            _ => (500, "An unexpected error occurred.")
        };
    }

    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception error, CancellationToken ct)
    {
        var problem = Describe(error);
        context.Response.StatusCode = problem.Item1;
        var details = new ProblemDetails { Status = problem.Item1, Title = problem.Item2 };
        if (error is PlannerException {Target: {} target}) details.Extensions["target"] = target;
        return await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = context,
            ProblemDetails = details });
    }
}
