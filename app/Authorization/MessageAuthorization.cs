using Microsoft.AspNetCore.Authorization;

namespace Unbreakable.Authorization;

public class MessageRequirement : IAuthorizationRequirement
{
    public MessageRequirement(string relation)
    {
        Relation = relation;
    }

    public string Relation { get; }
}

public class MessageAuthorizationHandler : AuthorizationHandler<MessageRequirement>
{
    private readonly Pdp _pdp;
    private readonly IHttpContextAccessor _accessor;

    public MessageAuthorizationHandler(Pdp pdp, IHttpContextAccessor accessor)
    {
        _pdp = pdp;
        _accessor = accessor;
    }

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, MessageRequirement requirement)
    {
        var sub = context.User.FindFirst("sub")?.Value;
        var routeId = _accessor.HttpContext?.Request.RouteValues["id"]?.ToString();

        if (string.IsNullOrEmpty(sub) || !Guid.TryParse(routeId, out var messageId))
        {
            return;
        }

        if (await _pdp.CheckAsync(sub, requirement.Relation, messageId))
        {
            context.Succeed(requirement);
        }
    }
}
