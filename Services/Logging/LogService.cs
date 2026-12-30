using MIS.KPI.Data;
using MIS.KPI.Models;
using MIS.KPI.Models.Logging;

namespace MIS.KPI.Services.Logging;

public sealed class LogService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public LogService(
        IServiceScopeFactory scopeFactory,
        IHttpContextAccessor httpContextAccessor)
    {
        _scopeFactory = scopeFactory;
        _httpContextAccessor = httpContextAccessor;
    }

    public void Add(string user, string action, string detail)
    {
        using var scope = _scopeFactory.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var sessionId = _httpContextAccessor.HttpContext?
            .Session.GetString("LoginSessionId") ?? "";

        db.Logs.Add(new LogActivityEntity
        {
            UserName = user,
            Action = action,
            Detail = detail,
            SessionId = sessionId,
            TimestampUtc = DateTime.UtcNow
        });

        db.SaveChanges();
    }
}
