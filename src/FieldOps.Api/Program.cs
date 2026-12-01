using System.Security.Claims;
using System.Text;
using FieldOps.Api.Auth;
using FieldOps.Api.Realtime;
using FieldOps.Application.Abstractions;
using FieldOps.Domain.Events;
using FieldOps.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure(
    builder.Configuration.GetConnectionString("Default") ?? throw new InvalidOperationException("ConnectionStrings:Default is missing"),
    builder.Configuration.GetSection("Push").Get<FieldOps.Infrastructure.Notifications.PushOptions>() ?? new());

builder.Services.AddControllers().AddJsonOptions(o =>
    o.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddSignalR().AddJsonProtocol(o =>
    o.PayloadSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));

// Real-time (connected users) - singletons because they hold connection state.
builder.Services.AddSingleton<PresenceTracker>();
builder.Services.AddSingleton<IPresenceTracker>(sp => sp.GetRequiredService<PresenceTracker>());
builder.Services.AddSingleton<IRealtimeNotifier, SignalRRealtimeNotifier>();

// ---- Authentication: JWT for humans, API key for the Agent --------------------------------------
var jwt = builder.Configuration.GetSection("Jwt").Get<JwtOptions>() ?? throw new InvalidOperationException("Jwt section missing");
builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton<JwtTokenService>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true, ValidIssuer = jwt.Issuer,
            ValidateAudience = true, ValidAudience = jwt.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
            ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30)
        };
        // Browsers cannot set headers on WebSocket upgrades, so SignalR sends the token as a query parameter.
        o.Events = new JwtBearerEvents
        {
            OnMessageReceived = ctx =>
            {
                var token = ctx.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(token) && ctx.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                    ctx.Token = token;
                return Task.CompletedTask;
            }
        };
    })
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, AgentKeyAuthenticationHandler>(
        AgentKeyAuthenticationHandler.SchemeName, null);

builder.Services.AddAuthorizationBuilder()
    .AddPolicy("Dispatcher", p => p.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme).RequireRole("Dispatcher"))
    .AddPolicy("Technician", p => p.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme).RequireRole("Technician"))
    .AddPolicy("AnyUser", p => p.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme).RequireAuthenticatedUser())
    .AddPolicy("Agent", p => p.AddAuthenticationSchemes(AgentKeyAuthenticationHandler.SchemeName).RequireAuthenticatedUser());

builder.Services.AddHttpClient();

builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [])
    .AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

var app = builder.Build();

// Map domain errors to meaningful HTTP codes (enforced server-side, independent of the UI).
app.UseExceptionHandler(errApp => errApp.Run(async ctx =>
{
    var ex = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
    (int code, string msg) = ex switch
    {
        InvalidStateTransitionException e => (StatusCodes.Status409Conflict, e.Message),
        // Business-rule violations raised by the domain/application layers (e.g. "event is no longer active",
        // "not available", "already assigned"): the request is valid but conflicts with the current state.
        InvalidOperationException e => (StatusCodes.Status409Conflict, e.Message),
        ArgumentException e => (StatusCodes.Status400BadRequest, e.Message),
        KeyNotFoundException e => (StatusCodes.Status404NotFound, e.Message),
        UnauthorizedAccessException e => (StatusCodes.Status403Forbidden, e.Message),
        _ => (StatusCodes.Status500InternalServerError, "Unexpected error")
    };
    if (code == 500) app.Logger.LogError(ex, "Unhandled exception");
    ctx.Response.StatusCode = code;
    await ctx.Response.WriteAsJsonAsync(new { error = msg });
}));

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();   // TLS everywhere outside local dev
}

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHub<EventsHub>("/hubs/events");
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

await app.Services.InitializeDatabaseAsync();
app.Run();

public partial class Program;
