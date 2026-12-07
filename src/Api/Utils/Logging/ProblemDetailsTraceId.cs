using Defra.WasteOrganisations.Api.Versioning;
using Microsoft.Extensions.Options;

namespace Defra.WasteOrganisations.Api.Utils.Logging;

public static class ProblemDetailsTraceId
{
    public static void Apply(ProblemDetailsContext context)
    {
        var request = context.HttpContext.Request;
        var traceHeader = context.HttpContext.RequestServices.GetRequiredService<IOptions<TraceHeader>>().Value;
        var requestId = request.Headers[traceHeader.Name].ToString();

        if (string.IsNullOrWhiteSpace(requestId))
            return;

        // spec 0011, Decisions
        if (
            !AcceptHeaderVersionResolver.TryResolve(request.Headers.Accept.ToArray(), out var version)
            || version is not 2
        )
            return;

        context.ProblemDetails.Extensions["traceId"] = requestId;
    }
}
