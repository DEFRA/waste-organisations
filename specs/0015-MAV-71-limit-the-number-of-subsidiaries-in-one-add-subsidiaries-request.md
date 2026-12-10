# MAV-71: Limit the number of subsidiaries in one add-subsidiaries request

| | |
|---|---|
| Type | Improvement: v2 `POST /organisations/{id}/subsidiaries/{service}` refuses a body whose `subsidiaries` holds more than 100 items with a `400` under `subsidiaries`, and `/openapi/v2.json` gives that array `maxItems: 100`. A request of 1 to 100 items is handled as today; no other endpoint, no schema and no v1 behaviour changes |
| Priority | P3 (Low): it closes an unrestricted resource consumption gap (OWASP API4:2023) before a service consumes v2; nothing is blocked by it, and no caller breaks today |
| Parent | MAV-10 Access to org data via Org API |
| Risk | Low (see Risks) |
| Source | Jira story MAV-71 as read on 10 December 2026 (background, Scenarios 1 to 3, two open questions; no comments); the review of #298 that raised the missing limit; the Manage Account architecture site, ADR-011 (100 for a bulk call), as cited by the story; the author's answers of 10 December 2026, recorded in Decisions; spec 0010 (delivered in #296, #298 and #301) |

## Problem/Opportunity

`POST /organisations/{id}/subsidiaries/{service}` (spec 0010) accepts any number of items in `subsidiaries`. Spec 0010, Decisions, "Batch size", set no upper limit, because no source gave one for this endpoint. The review of #298 raised it.

Without a limit, the only bound is Kestrel's default request body size of about 28.6 MB, around 350,000 items. Each request is deserialised and validated in memory, its organisations are looked up in one query, its links are read and checked against the rules of spec 0013, and it is stored in one save inside one transaction. One oversized request can hold a database connection and a large share of the API's memory. OWASP lists this as API4:2023 Unrestricted Resource Consumption.

What is already in place:

- `AddSubsidiariesRequest` (`src/Api/Dtos/AddSubsidiariesRequest.cs`): `Subsidiaries` has `[Required]` and `[MinLength(1)]`, and its summary says "with no upper limit".
- `AddSubsidiariesRequestValidator` (`src/Api/Dtos/Validation/AddSubsidiariesRequestValidator.cs`) runs `JsonPathValidator.ValidateNode` on the request, then walks every item: null items, the item's data annotations, an `organisationId` equal to the path `id`, and repeated ids. `AddSubsidiariesValidationFilter` runs it before the handler, so a `400` never reaches `ISubsidiaryService`.
- `OrganisationRequest.Addresses` already has `[MaxLength(5, ErrorMessage = "The {0} field must hold at most five items.")]`. The OpenAPI package turns it into `maxItems: 5` in `/openapi/v2.json` with no transformer, and `JsonPathValidator` reports it under `organisation.addresses`.
- `AddSubsidiariesSchemaTransformer` sets `minItems` 1 on `subsidiaries`; the v2 snapshot shows the array with `minItems: 1`, no `maxItems`, and the description "One or more subsidiaries, with no upper limit. …".

Who benefits: operations and the team, whose API cannot be tied up by one request; RPD Submit Data, which gets a documented limit before it integrates.

## Proposed Solution

### The limit

`AddSubsidiariesRequest` gains `internal const int MaxSubsidiaries = 100;` and `Subsidiaries` gains:

```csharp
[MaxLength(MaxSubsidiaries, ErrorMessage = "The {0} field must hold at most 100 items.")]
```

beside its `[MinLength(1)]`, in the pattern of `OrganisationRequest.Addresses`. The summary of `Subsidiaries` becomes "One to 100 subsidiaries. An `organisationId` may appear in one item only."

### Validation

`AddSubsidiariesRequestValidator.Validate` runs `JsonPathValidator.ValidateNode` on the request as now, which reports the count under `subsidiaries`. When `subsidiaries` holds more than `MaxSubsidiaries` items, it then returns at once, without the walk over the items: the `400` carries the `subsidiaries` key only, whatever the items hold. A request of 1 to 100 items is walked as today.

So a request over the limit costs its deserialisation and one count, never the per-item checks, the look-ups or a save. The response is the v2 validation problem details of spec 0010:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": { "subsidiaries": ["The subsidiaries field must hold at most 100 items."] }
}
```

The check order of spec 0010 ("Outcomes and errors") is unchanged: routing, authentication, authorisation, version and body checks come first, so an oversized body without credentials is still `401`, and one with the wrong version still `404` or `406`.

### OpenAPI

`/openapi/v2.json`: `subsidiaries` of `AddSubsidiariesRequest` gains `maxItems: 100`, which the OpenAPI package reads from `[MaxLength]`, and its `description` becomes the new summary. `AddSubsidiariesSchemaTransformer` does not change; its `minItems` stays. `OpenApiTests.OpenApiV2_VerifyAsExpected` is re-verified after its diff is read and shows only those two changes. `/openapi/v1.json` does not change.

### Code layout

| Path | Change |
|---|---|
| `src/Api/Dtos/AddSubsidiariesRequest.cs` | `MaxSubsidiaries`, `[MaxLength]` on `Subsidiaries`, and its summary |
| `src/Api/Dtos/Validation/AddSubsidiariesRequestValidator.cs` | Return after the request node when `subsidiaries` holds more than `MaxSubsidiaries` items, with a comment that points at spec 0015, Decisions |
| `tests/Api.Tests/Endpoints/OpenApi/Snapshots/OpenApiTests/OpenApiTests.OpenApiV2_VerifyAsExpected.verified.json` | Re-verified: `maxItems` and the description |

No route, endpoint description, service, schema, changelog, NuGet package, Mongo or v1 code changes. `README.md` does not change: it describes no v2 request body.

### Tests

The v2 OpenAPI snapshot is the only `*.verified.*` file that changes, on purpose, re-verified after its diff is read. Test data is synthetic; ids for over-limit requests are generated with `Guid.CreateVersion7()`, and need not be stored, since validation runs before any look-up.

| Project | Test |
|---|---|
| `Api.Tests` (`Dtos/AddSubsidiariesRequestValidatorTests.cs`) | The full set of cases of the limit: 100 valid items give no error; 101 items give exactly `subsidiaries`: "The subsidiaries field must hold at most 100 items."; 101 items that are each invalid (an `organisationId` that is not a GUID, a missing `joinerDate`, a repeat, the parent's id, a null item) still give only the `subsidiaries` key; 100 items with one invalid item give that item's key only, as today |
| `Api.Tests` (`Endpoints/Organisations/Subsidiaries/PostTests.cs`) | The wiring: 101 items give `400` with the `subsidiaries` key and the substitute `ISubsidiaryService` is not called; 100 items reach the service and give `201` |
| `Api.Tests` (`Endpoints/OpenApi/OpenApiTests.cs`) | v2 snapshot re-verified with `maxItems: 100` and the new description; v1 snapshot unchanged |
| `Api.IntegrationTests` (`Scenarios/AddSubsidiariesTests.cs`) | One case for the stack: a `SubsidiariesOverTheLimit` entry in `s_validationCases` with 101 items, which `InvalidBody_ShouldBeValidationProblemAndStoreNothing` checks for `400` under `subsidiaries` and no row stored |
| `Api.V1.Tests` | No test or snapshot changes; every test passes as it is |

### Work breakdown

One pull request: the limit, the early return and the document change are one rule with one test set, well within the size guide. Criterion 5 holds for the slice as a whole.

| Slice | Work | Criteria | Size | Verified by |
|---|---|---|---|---|
| 1 | "The limit", "Validation" and "OpenAPI": `MaxSubsidiaries` and `[MaxLength]` on `AddSubsidiariesRequest.Subsidiaries` with its summary, the early return in `AddSubsidiariesRequestValidator`, and the re-verified v2 snapshot | 1 to 5 | `well within the guide` | The limit and the early return, full cases: unit, `AddSubsidiariesRequestValidatorTests` in `Api.Tests`. The wiring through the filter to the `400` and to the service: `PostTests` in `Api.Tests`. The document: `OpenApiTests` in `Api.Tests`. Nothing stored against the real stack: one case in `AddSubsidiariesTests` in `Api.IntegrationTests`. `Api.V1.Tests` unchanged; the full gate |

## Acceptance Criteria

- [ ] 1. A v2 add-subsidiaries request with 1 to 100 items is handled as today: 100 valid items give no validation error and reach `ISubsidiaryService`, which returns the `201` of spec 0010 (Jira Scenario 1).
- [ ] 2. A request with 101 or more items returns `400` validation problem details with the error "The subsidiaries field must hold at most 100 items." under the key `subsidiaries`; `ISubsidiaryService` is not called and no `subsidiary` row is added or changed (Jira Scenario 2).
- [ ] 3. A request over the limit reports only the `subsidiaries` key: no item of it is validated, so invalid, null, repeated or parent ids among its items add no `subsidiaries[i]` key.
- [ ] 4. `/openapi/v2.json` gives `subsidiaries` of `AddSubsidiariesRequest` `maxItems: 100` and `minItems: 1`, described as one to 100 subsidiaries, with no other change; `/openapi/v1.json` is unchanged (Jira Scenario 3).
- [ ] 5. Every other behaviour is unchanged: the existing tests pass unedited apart from the re-verified v2 OpenAPI snapshot; authentication, version and body checks still come before validation; `Api.V1.Tests` passes with no test or snapshot changed; no changelog or NuGet package is added; the full gate passes.

## Out of Scope

- A request body size limit on this endpoint or the API, which would refuse an oversized body before deserialisation: a story of its own if one is wanted (author, 10 December 2026).
- Limits on any other endpoint, including `GET /organisations/{id}/subsidiaries/{service}`, which pages nothing today.
- Rate limiting or throttling per client.
- Splitting a large request on the server, or accepting a larger batch asynchronously.
- Notice to RPD integrators before release (Decisions, "Notice").

## Decisions

| Topic | Decision |
|---|---|
| Maximum | 100 items, the size ADR-011 gives for a bulk call (author, 10 December 2026). This supersedes spec 0010, Decisions, "Batch size" ("No upper limit on the number of items"), its request table's "with no upper limit", and its Risks entry "A request has no item limit…", which it mitigated with "a limit can be added later without a schema change". Spec 0010's earlier drafts had assumed the same 100 |
| How it is enforced | `[MaxLength]` on `Subsidiaries`, as `OrganisationRequest.Addresses` has: one attribute gives the validation error through `JsonPathValidator` and `maxItems` in the document, so the two cannot drift. No transformer change |
| Stop at the count | A request over the limit gets the `subsidiaries` error only, and its items are not validated (author, 10 December 2026): the point of the limit is that an oversized request costs no per-item work. A caller that trims the request to 100 items then sees any item errors. This narrows, for oversized requests only, spec 0010's "Every failing field is reported" |
| Message | "The subsidiaries field must hold at most 100 items.", in the form of "The addresses field must hold at most five items." and of `subsidiaries`' existing "must hold at least one item." |
| Body size | No request body limit is added (author, 10 December 2026); the item limit is what the story asks for. Deserialising a body up to Kestrel's default stays possible (Risks) |
| Notice | No notice to RPD integrators is needed before the limit applies (author, 10 December 2026): no service consumes v2 yet (spec 0013, Decisions, "Circle check removed"), so no caller breaks, and the limit is in `/openapi/v2.json` from the start |
| Priority | P3 (author, 10 December 2026). Jira shows Lowest; the spec records P3 because it closes an OWASP API4 gap before v2 goes live |
| Spec number | 0015, the next after 0014 |
| One slice | One pull request (author, 10 December 2026) |

## Open Questions

None. The story's two open questions, the maximum and notice to integrators, were answered by the author on 10 December 2026 (Decisions, "Maximum" and "Notice"). MAV-71 itself still lists them as open; updating the story is the author's.

## Dependencies

- Spec 0010, delivered, and spec 0013, delivered: the endpoint, validator and rules this limits.
- None on other teams.

## Risks

| Risk | Level | Mitigation |
|---|---|---|
| A caller needs more than 100 subsidiaries for one parent in one call | Low | It sends them in several requests: each item's outcome is independent, and a repeat gives `UNCHANGED`. The limit is a constant and the document shows it, so raising it is a one-line change with a snapshot diff |
| A body up to about 28.6 MB is still read and deserialised before the count is checked | Low | The count stops every per-item check, look-up and save; a body size limit is out of scope and can be its own story |
| A caller that sends more than 100 items with errors fixes the count and only then sees the item errors | Low | Intended (Decisions, "Stop at the count"); the response names the limit |

## Notes

- Branches: `MAV-71-limit-the-number-of-subsidiaries-spec` for this spec, then `MAV-71-limit-the-number-of-subsidiaries-slice-1`, both from `main`.
- Specs 0010 and 0013 are delivered and are not edited; this spec records what it changes in Decisions.
- "How to test" for the slice: with write credentials and `version=2`, send 101 items with generated ids to a stored parent and expect `400` under `subsidiaries` and no row in `subsidiary`; send 100 items for organisations that exist and expect `201`. No changelog needs applying.
- The architecture site is named by title and not linked: this repository is public.
- Ids in the examples are synthetic.
