# MAV-18: Return the CDP request id as traceId in v2 errors

| | |
|---|---|
| Type | Bug: the `traceId` in a v2 error response becomes the id that the CDP logs hold as `trace.id`. v1 responses, what is logged, and every other member of an error response are unchanged |
| Priority | P2 (Medium): errors are harder to investigate, but the logs can still be searched by time and path (author, 4 December 2026) |
| Parent | MAV-10 Access to org data via Org API, through MAV-18 |
| Risk | Low (see Risks) |
| Source | The report of a `traceId` that matches no log entry, and the author's answers, 4 December 2026; the review comment on the README in pull request 306 and the author's answer, 7 December 2026; the CDP documentation page "Tracing" as read on 4 December 2026 |

## Problem/Opportunity

A caller who reports a failed request quotes the `traceId` from the response. Searching the CDP logs for it finds nothing, so the team has to search by time and path instead.

- **Current behaviour:** the response and the logs hold two unrelated ids.
  - `traceId` in the response is created by ASP.NET Core, through `AddProblemDetails()` in `src/Api/Program.cs`. It is not logged.
  - `trace.id` in the logs is the `x-cdp-request-id` header, which CDP adds to each request before it reaches the API. `WithCorrelationId` in `src/Api/Utils/Logging/WebApplicationBuilderExtensions.cs` logs it as `labels.CorrelationId`, and CDP's log pipeline renames it.
- **Expected behaviour:** the `traceId` of a v2 error response finds that request's log entries when searched for as `trace.id`.
- **Steps to reproduce:** in a CDP environment, send a v2 request that fails with a problem details body, such as `POST /organisations` with the body `{}`. Search OpenSearch for the `traceId` returned.
- **Impact:** anyone investigating a v2 error reported by a consumer.

## Proposed Solution

When the API writes a problem details body for a v2 request, it sets `traceId` to the value of the request's `x-cdp-request-id` header.

| Request | `traceId` |
|---|---|
| v2, with the header | The header's value |
| v2, header missing or blank (such as a local run) | The framework's id, as today |
| Any other request | The framework's id, as today |

### Code

- A new static class `ProblemDetailsTraceId` in `src/Api/Utils/Logging/`, with a method `Apply(ProblemDetailsContext context)` that implements the table.
- `Program.cs` passes it to `AddProblemDetails` as `CustomizeProblemDetails`. This covers the exception handler, the validation filters, the `409` responses and the version check, so no endpoint changes.
- The version comes from `AcceptHeaderVersionResolver.TryResolve`, because an error can happen before the version check has run.
- The header name comes from the existing `TraceHeader` options, which logging also uses.

### OpenAPI

Neither OpenAPI document has ever listed `traceId`: the framework adds it to every problem details body, but no error schema names it. The v2 document now does.

- A new schema transformer, `ProblemDetailsTraceIdSchemaTransformer` in `src/Api/Endpoints/`, adds an optional string member `traceId` to every schema whose type is `ProblemDetails` or derives from it: `ProblemDetails`, `HttpValidationProblemDetails`, `CreateOrganisationConflictResponse` and `AddSubsidiariesConflictResponse`.
- Its description says that `traceId` is the value of the `x-cdp-request-id` header, to search for as `trace.id` in the CDP logs, and that it is an id the API creates when the header is missing.
- `Program.cs` registers it for the v2 document only, so `/openapi/v1.json` is unchanged.

### README

The "API v2" section is removed. A README gives an overview of the service, not the behaviour of individual endpoints, which the OpenAPI documents describe (Decisions, "README").

### Work breakdown

One pull request: it is one rule, applied in one place.

| Slice | Work | Criteria | Size | Verified by |
|---|---|---|---|---|
| 1 | `ProblemDetailsTraceId`, its registration in `Program.cs`, the tests and the README change; "OpenAPI": `ProblemDetailsTraceIdSchemaTransformer`, its registration and the v2 OpenAPI snapshot. No change to endpoints, logging configuration or the v1 OpenAPI document | 1 to 8 | well within the guide | `Api.Tests`, through `WebApplicationFactory`: every case of criteria 1 to 5; `OpenApiTests` for criterion 8: the v2 snapshot shows `traceId` in each error schema and the v1 snapshot is unchanged. `Api.Tests` scrubs the framework's `traceId` by its value rather than by member name, so the snapshot shows the documented schema (raised in review of pull request 306, 7 December 2026). `Api.IntegrationTests` and `Api.V1.Tests`: existing tests pass unedited (criteria 6 and 7). By hand after deployment: the `traceId` of a v2 error finds its entries in OpenSearch |

## Acceptance Criteria

- [ ] 1. A v2 request with an `x-cdp-request-id` header that fails with `500` returns the header's value as `traceId`.
- [ ] 2. The same holds for a v2 `400` from validation, a `400` from an unreadable body, a `409`, and a `406` from an endpoint that only supports v1.
- [ ] 3. A v2 error for a request whose `x-cdp-request-id` is missing or blank still has a non-empty `traceId`.
- [ ] 4. A v1 `400` or `500` for a request with the header does not return the header's value as `traceId`.
- [ ] 5. A `406` for a malformed `version` does not return the header's value as `traceId`.
- [ ] 6. No other member, status code or header of an error response changes, and no `*.verified.*` file changes other than the v2 OpenAPI snapshot.
- [ ] 7. `Api.V1.Tests` passes with no test changed.
- [ ] 8. In `/openapi/v2.json`, every error schema lists `traceId` as a string, with a description of where its value comes from and the fallback; `/openapi/v1.json` is unchanged.

## Out of Scope

- v1 error responses (Decisions, "v2 only").
- Responses with an empty body, such as `401`, `403` and `404`. They have no `traceId`.
- Returning the id in a response header or in successful responses.
- Logging the framework's id.
- Documenting `traceId` in `/openapi/v1.json`, where it has never been listed either.

## Decisions

| Topic | Decision |
|---|---|
| Story | Delivered under MAV-18 in a spec of its own (author, 4 December 2026). Spec 0010 is delivered and is not edited |
| v2 only | v1 keeps the framework's id (author, 4 December 2026), in line with the v1 freeze. A v1 error therefore still cannot be found in the logs by its `traceId` |
| Same member | `traceId` keeps its name and changes its value, so the response shape stays the same. Spec 0008 describes `traceId` as the member the framework adds; for v2 this spec supersedes that for its value |
| No version above 2 | The rule checks for v2 exactly. No later version is planned: v2 is meant to replace v1, and versioning is then deprecated (author, 4 December 2026). The version check in `ProblemDetailsTraceId` is removed with versioning, and the rule then covers every error |
| OpenAPI | `traceId` is documented in `/openapi/v2.json`, with its fallback (raised in review of pull request 306, author, 7 December 2026). It had never been documented in either document, so this adds a member the API has always returned, not a new one. v1 stays undocumented, in line with the v1 freeze |
| README | The README's "API v2" section is removed rather than given a sentence about `traceId` (raised in review of pull request 306, author, 7 December 2026). It described individual endpoints, which a README should not; their behaviour is in `/openapi/v2.json` and in specs 0005 to 0011. The delivered specs that name that section are records and are not edited |
| Malformed `version` | It keeps the framework's id, because the request cannot be identified as v2 (proposed in this spec) |

## Open Questions

None.

## Dependencies

None. CDP already adds the header, and the API already logs it.

## Risks

| Risk | Level | Mitigation |
|---|---|---|
| A consumer parses `traceId` as a W3C trace context | Low | The format was never documented; the pull request says that the value changes |

## Notes

- The "OpenAPI" subsection, criterion 8 and the README change were made on 7 December 2026, after review of pull request 306; the spec was not yet delivered, so it was edited in place.
- A prototype of this rule was run on 4 December 2026 in a copy of the repo. It gave the results in the table above for v1 and v2 requests, and the existing `Api.Tests` passed.
