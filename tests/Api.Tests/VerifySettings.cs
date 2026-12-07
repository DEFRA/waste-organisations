using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Defra.WasteOrganisations.Api.Tests;

public static partial class VerifySettings
{
    [ModuleInitializer]
    public static void Initialize()
    {
        VerifierSettings.UseStrictJson();
        VerifierSettings.DontIgnoreEmptyCollections();
        // Scrubs the per-request traceId by its value rather than by member name, so that the OpenAPI
        // snapshot still shows the traceId schema it documents (spec 0011, OpenAPI)
        VerifierSettings.AddScrubber(builder =>
        {
            var scrubbed = FrameworkTraceId().Replace(builder.ToString(), "{Scrubbed}");
            builder.Clear().Append(scrubbed);
        });
        // Snapshots live in Snapshots/<TestClass>/ beside the test file, not next to it, so a
        // scenarios folder shows its test classes rather than every snapshot
        Verifier.DerivePathInfo(
            (sourceFile, projectDirectory, type, method) =>
                new PathInfo(
                    directory: Path.Combine(
                        Path.GetDirectoryName(sourceFile) ?? projectDirectory,
                        "Snapshots",
                        type.Name
                    ),
                    typeName: type.Name,
                    methodName: method.Name
                )
        );
    }

    // The W3C trace context the framework gives a problem details body as its traceId
    [GeneratedRegex("00-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}")]
    private static partial Regex FrameworkTraceId();
}
