using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Unbreakable.Data;
using Unbreakable.Models;

namespace Unbreakable.Services;

public class UserDirectory
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

    private readonly UnbreakableContext _db;
    private readonly IHttpClientFactory _clients;
    private readonly IConfiguration _configuration;
    private readonly ILogger<UserDirectory> _logger;

    public UserDirectory(UnbreakableContext db, IHttpClientFactory clients,
        IConfiguration configuration, ILogger<UserDirectory> logger)
    {
        _db = db;
        _clients = clients;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task EnsureAsync(HttpContext context)
    {
        var sub = context.User.FindFirst("sub")?.Value;
        if (string.IsNullOrEmpty(sub))
        {
            return;
        }

        var user = await _db.Users.FindAsync(sub);
        if (user != null && user.Email != null && DateTime.UtcNow - user.UpdatedAt < MaxAge)
        {
            return;
        }

        var email = await FetchEmailAsync(context);

        if (user == null)
        {
            _db.Users.Add(new AppUser { Sub = sub, Email = email, UpdatedAt = DateTime.UtcNow });
        }
        else if (email != null)
        {
            user.Email = email;
            user.UpdatedAt = DateTime.UtcNow;
        }

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            _db.ChangeTracker.Clear();
        }
    }

    private async Task<string> FetchEmailAsync(HttpContext context)
    {
        try
        {
            var header = context.Request.Headers.Authorization.ToString();
            var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header.Substring(7) : null;
            if (string.IsNullOrEmpty(token))
            {
                return null;
            }

            var request = new HttpRequestMessage(HttpMethod.Get,
                $"https://{_configuration["Auth0:Domain"]}/userinfo");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            var client = _clients.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(5);

            using var response = await client.SendAsync(request, context.RequestAborted);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Userinfo gaf {Status}", (int)response.StatusCode);
                return null;
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return document.RootElement.TryGetProperty("email", out var email) ? email.GetString() : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Userinfo kon niet opgehaald worden: {Error}", ex.Message);
            return null;
        }
    }
}
