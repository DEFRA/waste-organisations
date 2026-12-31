# MAV-45: Retrieve multiple organisations by ID

| | |
|---|---|
| Type | Feature: a new v2 endpoint, `POST /organisations/bulk-get`, returns up to 100 stored organisations with their current addresses, given a list of their ids. Each item is the one `GET /organisations/{id}` returns. No schema change, no change to an existing endpoint or response, and no v1 change |
| Priority | P3 (Low): Jira shows Lowest, no service consumes v2 yet, and no story found so far depends on this one. Confirmed by the author on 29 December 2026 |
| Parent | MAV-10 Access to org data via Org API |
| Risk | Low (see Risks) |
| Source | Jira story MAV-45 as read on 29 December 2026 (context, Scenarios 1 to 7, open questions, and the comment that flags it as blocked by MAV-65); Jira story MAV-65 and its comments, as read on 29 December 2026; Confluence "Organisations API - waste-organisations", "Retrieve Multiple Organisations by ID", as read on 29 December 2026; Confluence "Standardised v2 scenarios", published 16 December 2026; the author's answers of 29 December 2026, recorded in Decisions; specs 0004, 0006, 0010, 0012 and 0015 (delivered) |

## Problem/Opportunity

A service that needs several organisations from the W&CE Organisation Service has to send one `GET /organisations/{id}` for each. For a calculation or a list over many organisations that means many round trips, and the caller has to put the results together and handle each failure on its own.

This story adds one request that takes a list of ids and returns the organisations.

What is already in place:

- **The item.** `OrganisationDetailsResponse` is the general v2 organisation item (`doc/constraints.md`; spec 0012, Decisions). `OrganisationDetailsExtensions.ToDetailsItem` builds it, and both `GET /organisations/{id}` and `GET /organisations/{id}/subsidiaries/{service}` return it.
- **The read.** `OrganisationQueryExtensions.WithTypeAndCurrentAddresses` loads an organisation's type and its links with no `valid_to`. `PostgresOrganisationService.GetAsync` uses it for one id. No service method reads several organisations by id.
- **The limit.** `AddSubsidiariesRequest` holds at most 100 items through `[MaxLength]`, and `AddSubsidiariesRequestValidator` stops at the count when a request is over it (spec 0015).
- **An unknown id in a body.** `POST /organisations/{id}/subsidiaries/{service}` answers `400` with "No organisation has this id." under the JSON path of each item (spec 0010).
- **Routing.** `/organisations/{id:guid}` does not match `bulk-get`, but its path does, so `POST /organisations/bulk-get` gets `405` with `Allow: GET, PUT` from routing today, in every version.

Who benefits: RPD services, which the story is written for; and Meet Obligations and Manage Liabilities, which the Confluence page names as possible consumers.

## Proposed Solution

### The request

`POST /organisations/bulk-get`, version 2 only, `read` scope: it is a `POST` because the ids travel in the body, and it changes nothing.

```json
{
  "organisationIds": [
    "0199c0f6-1f7a-7c8e-9f3a-5b2d8c4e7a10",
    "0199c0f6-2a3b-7d4e-8f5a-6c7d8e9f0a1b"
  ]
}
```

Each id is bound as a string and trimmed, so a wrong value is a validation error under its JSON path and not an unreadable body. An id is accepted in the forms the add-subsidiaries request accepts, for example in upper case or without hyphens.

| Rule | Key | Message when broken |
|---|---|---|
| `organisationIds` is required | `organisationIds` | "The organisationIds field is required." |
| It holds at least one item | `organisationIds` | "The organisationIds field must hold at least one item." |
| It holds at most 100 items, counted as sent, repeats included | `organisationIds` | "The organisationIds field must hold at most 100 items." |
| An item is not null and not blank | `organisationIds[i]` | "The organisation id is required." |
| An item is a GUID | `organisationIds[i]` | "The organisation id must be a GUID." |

Every failing item is reported, except that a request over the limit reports only the `organisationIds` key and its items are not checked, as spec 0015 decided for subsidiaries.

A repeated id is not an error. Two forms of one GUID are the same id.

### The response

`200 OK` with the organisations:

```json
{
  "organisations": [
    {
      "id": "0199c0f6-1f7a-7c8e-9f3a-5b2d8c4e7a10",
      "name": "Acme Waste Ltd",
      "companiesHouseNumber": "12345678",
      "regulatorNation": "GB-ENG",
      "organisationType": "LTD",
      "addresses": [
        {
          "addressTypes": ["REGISTERED"],
          "addressLine1": "12A High Street",
          "townOrCity": "Testville",
          "postcode": "AB1 2CD",
          "countryIso": "GB"
        }
      ]
    }
  ]
}
```

- Each item is an `OrganisationDetailsResponse`, equal to the item `GET /organisations/{id}` returns for that id. `/openapi/v2.json` is the definition of its members; the example is an illustration.
- Each organisation appears once, however many times its id was sent.
- Items are in ascending `id` order, as the database orders a `uuid`, whatever order the ids were sent in.
- An organisation is returned whatever its `validTo`, as `GET /organisations/{id}` does.
- External organisation ids are not returned (Decisions, "External ids").

### Outcomes and errors

The checks run in the order of the "Standardised v2 scenarios" page.

| Case | Status | Body |
|---|---|---|
| `version=2` is not requested: no `Accept` version, or `version=1` | `404` | Empty, from routing: v1 has no endpoint on this path |
| A `Content-Type` other than JSON | `415` | Empty |
| No or invalid credentials, also with an unsupported version | `401` | Empty (Jira Scenarios 5 and 6) |
| Credentials without the `read` scope | `403` | Empty |
| A version above 2, or a malformed one | `406` | Problem details, `detail: "Unsupported API version"` (Jira Scenario 7) |
| Malformed JSON, a value of the wrong JSON type, or an empty body | `400` | Problem details with a `detail` |
| A rule of "The request" is broken | `400` | Validation problem details keyed by JSON path (Jira Scenario 4) |
| No organisation has one or more of the ids | `400` | Validation problem details, below (Jira Scenario 2) |
| Otherwise | `200` | The organisations (Jira Scenarios 1 and 3) |
| An unexpected failure | `500` | Problem details with no internal information |

When any id is unknown, no organisation is returned, also when others were found. Every position that holds an unknown id is reported, so a repeated unknown id is reported at each of its positions:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": { "organisationIds[1]": ["No organisation has this id."] }
}
```

The body also carries the `traceId` of every v2 problem details body. An organisation that exists only in MongoDB is unknown to v2, as it is for `GET /organisations/{id}` (spec 0006).

### Persistence

`IPostgresOrganisationService` gains `BulkGetAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)`, which returns a closed set of records, as `CreateOrganisationResult` does:

```csharp
public abstract record BulkGetOrganisationsResult;
public sealed record OrganisationsFound(IReadOnlyList<Organisation> Organisations) : BulkGetOrganisationsResult;
public sealed record OrganisationsNotFound(IReadOnlyCollection<Guid> OrganisationIds) : BulkGetOrganisationsResult;
```

- **One query**, untracked, through EF Core LINQ: the organisations whose `id` is in the distinct ids, `WithTypeAndCurrentAddresses`, ordered by `id`. The primary key serves it. With at most 100 organisations and five current links each, it reads at most 500 link rows.
- **The unknown ids** are the distinct ids that no returned organisation has. If there are any, the result is `OrganisationsNotFound`; otherwise `OrganisationsFound`. No second query is sent.

Nothing is written, MongoDB is not read, and no changelog, entity or index changes. Nothing new is logged.

### OpenAPI

`/openapi/v2.json` gains `POST /organisations/bulk-get` under the tag "Organisations": the request and `200` schemas, the `400` and `500` responses, and the `Accept` header and `406` that `AcceptHeaderOperationTransformer` adds. `organisationIds` has `minItems: 1`, `maxItems: 100`, and items of type `string`, not null, with `format: uuid`. The package reads `maxItems` from `[MaxLength]`; a new `BulkGetOrganisationsSchemaTransformer` sets the rest.

The description reads: "Returns the stored organisations with the given ids, each as GET /organisations/{id} returns it, in ascending id order. An id sent more than once gives one organisation. An id that no organisation has gives 400 under its item, and no organisation is returned."

`OpenApiTests.OpenApiV2_VerifyAsExpected` is re-verified after its diff is read. `/openapi/v1.json` does not change.

### Code layout

| Path | Change |
|---|---|
| `src/Api/Dtos/BulkGetOrganisationsRequest.cs` | `OrganisationIds`, a nullable list of nullable strings with `[Required]`, `[MinLength(1)]` and `[MaxLength(MaxOrganisationIds)]`, where `MaxOrganisationIds` is 100; the parsed ids |
| `src/Api/Dtos/BulkGetOrganisationsResponse.cs` | The envelope: `organisations`, an array of `OrganisationDetailsResponse` |
| `src/Api/Dtos/Validation/BulkGetOrganisationsRequestValidator.cs` | The rules of "The request": `JsonPathValidator.ValidateNode` on the request, the early return over the limit, then the items |
| `src/Api/Endpoints/Organisations/BulkGet.cs` | `MapOrganisationsBulkGet`: `MapPost("/organisations/bulk-get", Handle)` with `.WithName("BulkGetOrganisations")`, `.WithTags("Organisations")`, summary and description, `.Produces<BulkGetOrganisationsResponse>()`, `.ProducesValidationProblem()`, `.ProducesProblem(500)`, `.RequireAuthorization(PolicyNames.Read)`, `.WithApiVersions(2)`, `.DisableValidation()` and `.AddEndpointFilter<BulkGetOrganisationsValidationFilter>()`. The handler calls `BulkGetAsync` once and matches the result |
| `src/Api/Endpoints/Organisations/BulkGetOrganisationsValidationFilter.cs`, `BulkGetOrganisationsSchemaTransformer.cs` | The filter that runs the validator; the transformer of "OpenAPI" |
| `src/Api/Mapping/BulkGetOrganisationsExtensions.cs` | The organisations to the response through `ToDetailsItem`; the `400` errors of the unknown ids, by position |
| `src/Api/Services/IPostgresOrganisationService.cs`, `PostgresOrganisationService.cs`, `BulkGetOrganisationsResult.cs` | "Persistence" |
| `src/Api/Endpoints/Endpoints.cs`, `src/Api/Program.cs` | `MapOrganisationsBulkGet()`; the schema transformer registered |
| `tests/Testing/Endpoints.cs` | `Organisations.BulkGet()` |

No existing endpoint, DTO, mapping or route changes. No NuGet package is added.

### Tests

The v2 OpenAPI snapshot is the only existing `*.verified.*` file that changes, on purpose. Test data is synthetic.

| Project | Test |
|---|---|
| `Api.Tests` (new `Dtos/BulkGetOrganisationsRequestValidatorTests.cs`) | The full set of cases of the body rules: a missing and an empty list; a null, a blank and a non-GUID item, each with its key and message; failures in two items report both; 100 ids pass; 101 ids, valid or not, give the `organisationIds` key only; an id in upper case, without hyphens and with outer spaces passes; a repeated id passes |
| `Api.Tests` (`Services/PostgresOrganisationServiceTests.cs`) | With the query replaced: every id found gives `OrganisationsFound`; one of two unknown gives `OrganisationsNotFound` with that id only; a repeated id is queried once. The query's SQL, through `ToQueryString`, filters links on `valid_to IS NULL` and orders by the organisation's id |
| `Api.Tests` (new `Mapping/BulkGetOrganisationsExtensionsTests.cs`) | The organisations map in the order given. An unknown id sent twice, once in another form, is reported at both positions, and a found id at none |
| `Api.Tests` (new `Endpoints/Organisations/BulkGetTests.cs`, with a substitute `IPostgresOrganisationService`) | `OrganisationsFound`: `200` and a Verify snapshot of the body. `OrganisationsNotFound`: `400` under `organisationIds[1]`. An invalid body: `400`, and the service is not called. An item that is a JSON number: `400` with a `detail`. No credentials: `401`, empty, also with `version=99`. A write-only client: `403`, empty. No version and `version=1`: `404`, empty. `version=99` and `version=abc`: `406` with "Unsupported API version" |
| `Api.Tests` (`Endpoints/OpenApi/OpenApiTests.cs`) | v2 snapshot re-verified; v1 snapshot unchanged |
| `Api.IntegrationTests` (new `Scenarios/BulkGetOrganisationsTests.cs`) | What needs Postgres. Two organisations requested in descending id order, one of them twice: `200`, two items in ascending id order, each equal to the item of `GET /organisations/{id}`. One stored and one unknown id: `400` under the unknown id's position, with no organisation in the body |
| `Api.V1.Tests` | No test or snapshot changes; every test passes as it is |

### Work breakdown

One pull request: one read with one rule set. The unknown-id `400` is a possible seam and is kept with the read, because both outcomes come from the same query and are reviewed as one decision (author, 29 December 2026).

| Slice | Work | Criteria | Size | Verified by |
|---|---|---|---|---|
| 1 | The whole of the Proposed Solution: the DTOs, validator and filter, `BulkGet.cs`, the schema transformer, the mapping, `BulkGetAsync` with its result records, the registrations, and the re-verified v2 snapshot | 1 to 10 | over the guide: found and unknown ids come from the same query and are reviewed as one decision | The body rules, full cases: unit, `BulkGetOrganisationsRequestValidatorTests` in `Api.Tests`. Found, unknown and repeated ids, full cases: unit, `PostgresOrganisationServiceTests` and `BulkGetOrganisationsExtensionsTests` in `Api.Tests`. The endpoint, one succeeding case and one refused case per route (`400` from the filter, from the service result and from an unreadable body, `401`, `403`, `404`, `406`): `BulkGetTests` in `Api.Tests`. The document: `OpenApiTests` in `Api.Tests`. The query and its order against stored data, one succeeding and one refused case: `BulkGetOrganisationsTests` in `Api.IntegrationTests`. `Api.V1.Tests` unchanged; the full gate |

## Acceptance Criteria

- [ ] 1. A v2 `POST /organisations/bulk-get` with the ids of stored organisations in `organisationIds` and credentials with the `read` scope returns `200` with `organisations` holding each of them, and each item equals the item `GET /organisations/{id}` returns for that id (Jira Scenario 1).
- [ ] 2. The items are in ascending `id` order, whatever order the ids were sent in.
- [ ] 3. An id sent more than once, also in another accepted form, returns `200` with that organisation once (Jira Scenario 3).
- [ ] 4. When no organisation has one or more of the ids, the response is `400` validation problem details with "No organisation has this id." under `organisationIds[i]` for every position that holds an unknown id and for no other, and no organisation is returned (Jira Scenario 2).
- [ ] 5. A missing or empty `organisationIds`, and a null, blank or non-GUID item, return `400` validation problem details with the message of "The request" under the JSON path; every failing item is reported and the service is not called (Jira Scenario 4).
- [ ] 6. A request with 100 ids is accepted. One with 101 or more, repeats included, returns `400` with "The organisationIds field must hold at most 100 items." under `organisationIds` and no other key, whatever the items hold, and the service is not called.
- [ ] 7. A caller without valid credentials gets `401` with an empty body, also when it asks for an unsupported version; one without the `read` scope gets `403` with an empty body (Jira Scenarios 5 and 6).
- [ ] 8. With valid credentials, an unsupported or malformed version returns `406` problem details with the detail "Unsupported API version" (Jira Scenario 7); a request with no version or with `version=1` returns `404` with an empty body.
- [ ] 9. `/openapi/v2.json` documents `POST /organisations/bulk-get` with its request, `200`, `400` and `406` responses, and `organisationIds` with `minItems: 1`, `maxItems: 100` and items with `format: uuid`; `/openapi/v1.json` is unchanged.
- [ ] 10. Nothing else changes: `Api.V1.Tests` passes with no test or snapshot changed, the existing tests pass unedited apart from the re-verified v2 OpenAPI snapshot, no changelog, EF Core migration or NuGet package is added, and the full gate passes.

## Out of Scope

- External organisation ids, and the `referenceNumbers` of the Confluence example: MAV-65 and the story that returns them.
- Registrations, subsidiaries, compliance schemes, ended addresses and any other history. Reading subsidiaries in bulk is MAV-20.
- Partial results: a `200` that returns some organisations and lists or omits the rest.
- Look-up by any identifier other than the organisation's own id, and listing or searching organisations in v2.
- Paging, and a request body size limit.
- Reading MongoDB, or migrating organisations that exist only there.
- A response-time target: the story says "Agreed response time metrics" and gives no figure.
- A v1 endpoint on this path.

## Decisions

| Topic | Decision |
|---|---|
| External ids | Left out (author, 29 December 2026), so MAV-65 does not block this story. The other v2 organisation reads return none either (spec 0012, Decisions, "External ids"). The story that returns them adds them to the shared item, and this endpoint then returns them too |
| Data | Current details only, the item of `GET /organisations/{id}` (author, 29 December 2026). This answers the story's first open question |
| Unknown id | `400` naming every unknown id, and no organisation returned (author, 29 December 2026), in the pattern of spec 0010. The story records a preference for an error. A `200` with a list of the missing ids, and leaving them out silently, were considered and not chosen |
| Repeated id | Returned once, not refused (author, 29 December 2026). Add-subsidiaries refuses a repeat because two items could carry different dates; in a read a repeat has no second meaning |
| Order | Ascending `id` (author, 29 December 2026), as `GET /organisations/{id}/subsidiaries/{service}` |
| Maximum | 100, enforced as spec 0015 does, as the story asks: `[MaxLength]`, and no item checks over the limit. The ids are counted as sent, so the count needs no parsing (assumption of this spec) |
| Permission | The `read` scope, and `403` without it. "Standardised v2 scenarios" says `read` is the permission to retrieve data, whatever the method. This answers the story's last open question |
| Item messages | "The organisation id is required." and "The organisation id must be a GUID.": an item of the list has no member name for the usual "The … field" (assumption of this spec) |
| Names in code | The operation is `BulkGetOrganisations`, after the path, so the types are `BulkGetOrganisationsRequest` and `BulkGetOrganisationsResponse`. The envelope has the shape of `GetOrganisationDetailsResponse` but is a type of its own, as the stack rule names envelopes after the endpoint |
| Message text | "No organisation has this id." is repeated in the new mapping, not shared with `SubsidiaryExtensions`: moving it would be a refactor of earlier code (assumption of this spec) |
| One slice | One pull request (author, 29 December 2026) |
| Spec number | 0018, the next after 0017 on `main` |
| v1 routing | No v1 endpoint changes. On this path only, a v1 `POST` or `DELETE` gets `404` instead of today's `405`, because the path now has its own route, which v1 does not see |

## Open Questions

None that block development. The story's open questions are answered in Decisions. The decisions marked "assumption of this spec" are for the review of this spec to confirm.

## Dependencies

- Specs 0004, 0006, 0010, 0012 and 0015, delivered: versioning, the item and its query, the unknown-id pattern and the limit.
- Not MAV-65 (Decisions, "External ids").
- MAV-133 is in progress and also changes `Endpoints.cs`, `Program.cs` and the v2 OpenAPI snapshot. Whichever is merged second is rebased, and the snapshot is verified again.
- None on other teams.

## Risks

| Risk | Level | Mitigation |
|---|---|---|
| One unknown id fails the whole request, so a caller whose list holds an id that v2 does not have, such as an organisation that exists only in MongoDB, gets no data | Low | Chosen by the author. The `400` names every unknown id at once, so the caller can drop them and send one more request. No endpoint deletes an organisation |
| A caller needs more than 100 organisations | Low | It sends several requests. The limit is one constant and the document shows it |
| The consumers named on Confluence may need history or subsidiaries, which this does not return | Low | The Confluence page still has those needs as open questions; a later story can add them when a consumer states them |

## Notes

- Branches: `MAV-45-retrieve-multiple-organisations-by-id-spec` for this spec, then `MAV-45-retrieve-multiple-organisations-by-id-slice-1`, both from `main`.
- The path exists only in version 2. There, another method on it, such as `GET /organisations/bulk-get`, gets routing's `405` instead of today's `404`. In v1 it stays `404`.
- "How to test" for the slice: with write credentials and `version=2`, create two organisations; then with read credentials send both ids to `POST /organisations/bulk-get` and expect `200` with both. Send one id twice and expect it once. Add an id that no organisation has and expect `400` under its position. Send `abc`, an empty list and 101 ids, and expect `400` for each. No changelog needs applying.
- Updating MAV-45 is the author's: the three gaps in Scenarios 2 to 4, the answered open questions, and the flag that says it is blocked by MAV-65. The Confluence response example is incomplete and shows `referenceNumbers`, which this endpoint does not return.
- Ids and names in the examples are synthetic.
