using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Services;
using Aasu.GraduateApply.Services.Workflow;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Aasu.GraduateApply.Endpoints;

/// <summary>Filters shared by the workflow endpoints.</summary>
public static class WorkflowFilters
{
    /// <summary>
    /// Business-rule refusals become { error: code } (or { errors: { field: code } }) with their status code;
    /// a lost concurrency race becomes 409 concurrencyConflict. Nothing internal is put in the answer.
    /// </summary>
    public static async ValueTask<object?> Errors(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try { return await next(context); }
        catch (WorkflowException ex) { return Result(ex); }
        catch (DbUpdateConcurrencyException) { return Http.Error("concurrencyConflict", StatusCodes.Status409Conflict); }
    }

    public static IResult Result(WorkflowException ex) => ex.Details switch
    {
        Dictionary<string, string> fields when ex.Code == "validation" => Http.Fields(fields, ex.Status),
        null => Http.Error(ex.Code, ex.Status),
        var details => Results.Json(new { error = ex.Code, details }, statusCode: ex.Status),
    };

    /// <summary>
    /// If-Match: "7" (or W/"7", or 7) — the application version the client last saw. A change against an older
    /// version is refused with 409 staleVersion instead of overwriting someone else's work.
    /// </summary>
    public static ValueTask<object?> IfMatch(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var header = context.HttpContext.Request.Headers.IfMatch.ToString().Trim();
        if (header.Length > 0 && header != "*")
        {
            var raw = header.StartsWith("W/", StringComparison.Ordinal) ? header[2..] : header;
            if (!int.TryParse(raw.Trim('"'), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var version))
                return ValueTask.FromResult<object?>(Http.Error("badIfMatch"));
            context.HttpContext.RequestServices.GetRequiredService<RequestState>().ExpectedVersion = version;
        }
        return next(context);
    }

    /// <summary>
    /// Idempotency-Key: a client-chosen key (8–100 characters). The first request with a key runs; a repeat with the
    /// same key from the same person to the same endpoint gets the stored answer instead of running again, so a
    /// double-click or a network retry cannot decide, enroll or submit twice. The key is claimed before the request
    /// runs (unique index), so two copies arriving together cannot both run: the second gets 409 requestInProgress.
    /// </summary>
    public static async ValueTask<object?> Idempotency(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var key = http.Request.Headers["Idempotency-Key"].ToString().Trim();
        if (key.Length == 0) return await next(context);
        if (key.Length is < 8 or > 100 || key.Any(c => c < 0x21 || c > 0x7e)) return Http.Error("badIdempotencyKey");

        var scope = Scope(http);
        var hash = await HashAsync(http, context);
        var factory = http.RequestServices.GetRequiredService<IServiceScopeFactory>();
        var clock = http.RequestServices.GetRequiredService<AdmissionsClock>();

        using (var claim = factory.CreateScope())
        {
            var db = claim.ServiceProvider.GetRequiredService<AppDbContext>();
            var existing = await db.IdempotencyRecords.AsNoTracking().FirstOrDefaultAsync(r => r.Scope == scope && r.Key == key, http.RequestAborted);
            if (existing is not null) return Replay(existing, hash);
            db.IdempotencyRecords.Add(new IdempotencyRecord { Scope = scope, Key = key, RequestHash = hash, CreatedAt = clock.UtcNow });
            try { await db.SaveChangesAsync(http.RequestAborted); }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                existing = await db.IdempotencyRecords.AsNoTracking().FirstOrDefaultAsync(r => r.Scope == scope && r.Key == key, http.RequestAborted);
                return existing is null ? Http.Error("requestInProgress", StatusCodes.Status409Conflict) : Replay(existing, hash);
            }
        }

        object? result;
        try { result = await next(context); }
        catch
        {
            await ReleaseAsync(factory, scope, key);
            throw;
        }

        var status = (result as IStatusCodeHttpResult)?.StatusCode ?? StatusCodes.Status200OK;
        if (status is < 200 or >= 300)
        {
            await ReleaseAsync(factory, scope, key);   // a refusal is not stored: the same request may succeed later
            return result;
        }
        var value = result is IResult ? (result as IValueHttpResult)?.Value : result;
        var json = value is null ? null : JsonSerializer.Serialize(value, value.GetType(),
            http.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions);
        using (var store = factory.CreateScope())
        {
            var db = store.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.IdempotencyRecords.Where(r => r.Scope == scope && r.Key == key)
                .ExecuteUpdateAsync(u => u.SetProperty(r => r.StatusCode, status).SetProperty(r => r.ResponseJson, json is { Length: <= 64_000 } ? json : null));
        }
        return result;
    }

    private static IResult Replay(IdempotencyRecord r, string hash)
    {
        if (r.RequestHash != hash) return Http.Error("idempotencyKeyReused", StatusCodes.Status422UnprocessableEntity);
        if (r.StatusCode == 0) return Http.Error("requestInProgress", StatusCodes.Status409Conflict);
        return r.ResponseJson is null ? Results.StatusCode(r.StatusCode) : Results.Content(r.ResponseJson, "application/json", Encoding.UTF8, r.StatusCode);
    }

    private static async Task ReleaseAsync(IServiceScopeFactory factory, string scope, string key)
    {
        using var s = factory.CreateScope();
        var db = s.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.IdempotencyRecords.Where(r => r.Scope == scope && r.Key == key && r.StatusCode == 0).ExecuteDeleteAsync();
    }

    /// <summary>Who sent it and where: "staff:12:POST /api/applications/5/decision".</summary>
    private static string Scope(HttpContext http)
    {
        var staff = http.User.Identities.FirstOrDefault(i => i.IsAuthenticated && i.AuthenticationType == Schemes.Staff);
        var applicant = http.User.Identities.FirstOrDefault(i => i.IsAuthenticated && i.AuthenticationType == Schemes.Applicant);
        var who = staff is not null ? $"staff:{new System.Security.Claims.ClaimsPrincipal(staff).UserId()}"
            : applicant is not null ? $"applicant:{new System.Security.Claims.ClaimsPrincipal(applicant).UserId()}" : "anonymous";
        var s = $"{who}:{http.Request.Method} {http.Request.Path}";
        return s.Length > 200 ? s[..200] : s;
    }

    /// <summary>A hash of the request's arguments, so a key reused for a different request is noticed.</summary>
    private static Task<string> HashAsync(HttpContext http, EndpointFilterInvocationContext context)
    {
        var options = http.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
        var parts = context.Arguments
            .Where(a => a is string or int or bool
                || (a is not null && (a.GetType().Name.EndsWith("Request", StringComparison.Ordinal) || a.GetType().Name.EndsWith("Input", StringComparison.Ordinal))
                    && a.GetType().Namespace?.StartsWith("Aasu.", StringComparison.Ordinal) == true))
            .Select(a => JsonSerializer.Serialize(a, a!.GetType(), options));
        var text = $"{http.Request.Path}|{string.Join('|', parts)}";
        return Task.FromResult(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))));
    }

    /// <summary>Only staff holding the permission (through any role) may call the endpoint.</summary>
    public static RouteHandlerBuilder RequirePermission(this RouteHandlerBuilder b, string permission) =>
        b.AddEndpointFilter(async (context, next) =>
        {
            var access = context.HttpContext.RequestServices.GetRequiredService<AccessService>();
            var s = await access.StaffAsync(context.HttpContext.RequestAborted);
            return s.Has(permission) ? await next(context) : Http.Error("forbidden", StatusCodes.Status403Forbidden);
        });

    /// <summary>The usual filters for an endpoint that changes workflow state.</summary>
    public static RouteHandlerBuilder WorkflowCommand(this RouteHandlerBuilder b) =>
        b.AddEndpointFilter(Idempotency).AddEndpointFilter(IfMatch);

    public static RouteGroupBuilder WithWorkflowErrors(this RouteGroupBuilder g)
    {
        g.AddEndpointFilter(Errors);
        return g;
    }
}
