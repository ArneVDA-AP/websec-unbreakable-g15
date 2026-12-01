using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Newtonsoft.Json;
using Unbreakable.Authorization;
using Unbreakable.Data;
using Unbreakable.Models;
using Unbreakable.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<UnbreakableContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Unbreakable")));

builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy => policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));

var authority = $"https://{builder.Configuration["Auth0:Domain"]}/";

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Authority = authority;
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = authority,
            ValidAudience = builder.Configuration["Auth0:Audience"],
            ValidAlgorithms = new[] { SecurityAlgorithms.RsaSha256 },
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = "sub"
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAssertion(_ => false)
        .Build();

    options.AddPolicy("CanRead", policy => policy
        .RequireAuthenticatedUser()
        .AddRequirements(new MessageRequirement(Pdp.CanRead)));

    options.AddPolicy("CanDelete", policy => policy
        .RequireAuthenticatedUser()
        .AddRequirements(new MessageRequirement(Pdp.CanDelete)));
});

builder.Services.AddHttpContextAccessor();
builder.Services.AddHttpClient();
builder.Services.AddSingleton<Pdp>();
builder.Services.AddScoped<IAuthorizationHandler, MessageAuthorizationHandler>();
builder.Services.AddScoped<UserDirectory>();
builder.Services.AddSingleton<OutboxProcessor>();
builder.Services.AddHostedService<OutboxWorker>();

var app = builder.Build();

// Databank aanmaken en vullen met voorbeeldberichten.
// De databank kan iets later opstarten dan de app, dus we proberen een paar keer.
using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetRequiredService<UnbreakableContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

    for (var attempt = 1; attempt <= 30; attempt++)
    {
        try
        {
            context.Database.EnsureCreated();
            SeedData.Initialize(context);
            break;
        }
        catch (Exception ex) when (attempt < 30)
        {
            logger.LogWarning("Databank nog niet bereikbaar ({Error}), poging {Attempt}", ex.Message, attempt);
            Thread.Sleep(2000);
        }
    }
}

app.UseDeveloperExceptionPage();
app.UseCors();

// De SPA: index.html, JavaScript en CSS uit wwwroot.
app.UseDefaultFiles();
app.UseStaticFiles();

app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (PdpUnavailableException) when (!context.Response.HasStarted)
    {
        context.Response.Clear();
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await context.Response.WriteAsJsonAsync(new { error = "Autorisatie is tijdelijk niet beschikbaar." });
    }
});

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => "ok").AllowAnonymous();

app.MapGet("/config", () => Results.Json(new
{
    domain = builder.Configuration["Auth0:Domain"],
    clientId = builder.Configuration["Auth0:ClientId"],
    audience = builder.Configuration["Auth0:Audience"]
})).AllowAnonymous();

var api = app.MapGroup("/api").RequireAuthorization();

api.AddEndpointFilter(async (context, next) =>
{
    var directory = context.HttpContext.RequestServices.GetRequiredService<UserDirectory>();
    await directory.EnsureAsync(context.HttpContext);
    return await next(context);
});

api.MapGet("/users", async (UnbreakableContext db) =>
{
    var users = await db.Users.OrderBy(u => u.Email).ToListAsync();
    return Results.Ok(users.Select(u => new UserView(u.Sub, u.Email ?? u.Sub)).ToList());
});

api.MapGet("/messages", async (HttpContext http, UnbreakableContext db, Pdp pdp) =>
{
    var ids = await pdp.ListAsync(CurrentUser(http), Pdp.CanRead);
    MarkTruncated(http, ids, pdp);

    var inbox = db.Messages.Where(m => ids.Contains(m.Id));

    var from = http.Request.Query["from"].ToString();
    if (!string.IsNullOrEmpty(from))
    {
        inbox = inbox.Where(m => m.Sender == from);
    }

    var messages = await inbox.OrderByDescending(m => m.SentAt).ToListAsync();
    return Results.Ok(await ToViews(db, messages));
});

api.MapGet("/messages/search", async (HttpContext http, UnbreakableContext db, Pdp pdp) =>
{
    var ids = await pdp.ListAsync(CurrentUser(http), Pdp.CanRead);
    MarkTruncated(http, ids, pdp);

    var q = http.Request.Query["q"].ToString();
    var pattern = "%" + q.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    var messages = await db.Messages
        .Where(m => ids.Contains(m.Id))
        .Where(m => EF.Functions.ILike(m.Subject, pattern, "\\") || EF.Functions.ILike(m.Body, pattern, "\\"))
        .OrderByDescending(m => m.SentAt)
        .ToListAsync();

    return Results.Ok(await ToViews(db, messages));
});

api.MapGet("/messages/export", async (HttpContext http, UnbreakableContext db, Pdp pdp) =>
{
    var ids = await pdp.ListAsync(CurrentUser(http), Pdp.CanRead);
    MarkTruncated(http, ids, pdp);

    var messages = await db.Messages
        .Where(m => ids.Contains(m.Id))
        .OrderBy(m => m.SentAt)
        .ToListAsync();

    return Results.Text(
        JsonConvert.SerializeObject(await ToViews(db, messages), Formatting.Indented),
        "application/json");
});

api.MapGet("/messages/sent", async (HttpContext http, UnbreakableContext db, Pdp pdp) =>
{
    var ids = await pdp.ListAsync(CurrentUser(http), Pdp.CanDelete);
    MarkTruncated(http, ids, pdp);

    var messages = await db.Messages
        .Where(m => ids.Contains(m.Id))
        .OrderByDescending(m => m.SentAt)
        .ToListAsync();

    var views = await ToViews(db, messages);
    return Results.Ok(views.Select(v => new SentView(v.Id, v.Recipient, v.RecipientLabel, v.SentAt)).ToList());
});

api.MapGet("/messages/{id:guid}", async (Guid id, UnbreakableContext db) =>
{
    var message = await db.Messages.FindAsync(id);
    if (message == null)
    {
        return Results.NotFound();
    }

    return Results.Ok((await ToViews(db, new List<Message> { message })).Single());
}).RequireAuthorization("CanRead");

api.MapPost("/messages", async (Message message, HttpContext http, UnbreakableContext db, OutboxProcessor outbox) =>
{
    var sender = CurrentUser(http);

    if (string.IsNullOrEmpty(message.Recipient) || !await db.Users.AnyAsync(u => u.Sub == message.Recipient))
    {
        return Results.BadRequest(new { error = "Onbekende ontvanger." });
    }

    message.Id = Guid.NewGuid();
    message.Sender = sender;
    message.SentAt = DateTime.UtcNow;

    db.Messages.Add(message);
    db.Outbox.Add(new OutboxEntry
    {
        Operation = OutboxEntry.Write,
        MessageId = message.Id,
        Sender = message.Sender,
        Recipient = message.Recipient,
        CreatedAt = DateTime.UtcNow
    });
    await db.SaveChangesAsync();

    await outbox.ProcessPendingAsync();

    return Results.Created($"/api/messages/{message.Id}", new { id = message.Id });
});

api.MapDelete("/messages/{id:guid}", async (Guid id, UnbreakableContext db, OutboxProcessor outbox) =>
{
    var message = await db.Messages.FindAsync(id);
    if (message == null)
    {
        return Results.NotFound();
    }

    db.Messages.Remove(message);
    db.Outbox.Add(new OutboxEntry
    {
        Operation = OutboxEntry.Delete,
        MessageId = message.Id,
        Sender = message.Sender,
        Recipient = message.Recipient,
        CreatedAt = DateTime.UtcNow
    });
    await db.SaveChangesAsync();

    await outbox.ProcessPendingAsync();

    return Results.NoContent();
}).RequireAuthorization("CanDelete");

app.Run();

static string CurrentUser(HttpContext http)
{
    return http.User.FindFirst("sub")?.Value;
}

static void MarkTruncated(HttpContext http, List<Guid> ids, Pdp pdp)
{
    if (ids.Count >= pdp.ListLimit)
    {
        http.Response.Headers["X-List-Truncated"] = "true";
    }
}

static async Task<List<MessageView>> ToViews(UnbreakableContext db, List<Message> messages)
{
    var subs = messages.SelectMany(m => new[] { m.Sender, m.Recipient }).Distinct().ToList();
    var labels = await db.Users
        .Where(u => subs.Contains(u.Sub))
        .ToDictionaryAsync(u => u.Sub, u => u.Email ?? u.Sub);

    string Label(string sub) => labels.TryGetValue(sub, out var label) ? label : sub;

    return messages.Select(m => new MessageView(
        m.Id, m.Sender, Label(m.Sender), m.Recipient, Label(m.Recipient),
        m.Subject, m.Body, m.SentAt, m.KeyLine, m.Mac)).ToList();
}
