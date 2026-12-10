# MAV-19: Retrieve subsidiaries details based on OrgID

| | |
|---|---|
| Type | Feature: a v2 `GET /organisations/{id}/subsidiaries/{service}` that returns the organisations that are direct subsidiaries of an organisation in a service today. The production image gains time zone data so that "today" is the date in London. No schema change; the existing v2 endpoints and every v1 endpoint are unchanged |
| Priority | P2 (Medium), as Jira shows: the story is In progress in MAV-10, and it is the first read of the links MAV-18 stores |
| Parent | MAV-10 Access to org data via Org API |
| Risk | Low (see Risks): a read with no schema change; the one change outside the endpoint is a package in the production image |
| Source | Jira story MAV-19 as read on 7 December 2026 (context, business rules, Scenarios 1 to 7, after its scenarios were rewritten that day; six comments, of 6, 14 and 29 October, 19 November (two) and 7 December 2026, the last being "Initial review and findings (7 December 2026)" with its answered questions); the "Get Subsidiaries for Organisation" section of the Confluence page "Organisations API - waste-organisations", version 50 of 3 December 2026; the author's answers of 7 December 2026 recorded in Decisions; specs 0004, 0005, 0006, 0007, 0010 and 0011 |

## Problem/Opportunity

MAV-18 (spec 0010) stores which organisations are subsidiaries of which, per service, with the date each joined. Nothing reads those links yet: a consumer that has added subsidiaries cannot ask the API for the subsidiaries of an organisation. MAV-19 adds that read.

What is already in place:

- **The links (spec 0010):** the table `subsidiary` (`parent_organisation_id`, `child_organisation_id`, `service`, `valid_from` and `valid_to` as dates, `external_subsidiary_id`, which nothing sets), `ISubsidiaryService` with `SubsidiaryService`, `WasteServiceCodes` (`rpd` only) and the route constraint `wasteService` (`src/Api/Endpoints/Organisations/Subsidiaries/WasteServiceRouteConstraint.cs`). `ix_subsidiary_parent_organisation_id` serves a read by parent.
- **The read of one organisation (specs 0006 and 0007):** `GET /organisations/{id}` in `src/Api/Endpoints/Organisations/GetDetails.cs`, the item `OrganisationDetailsResponse`, the mapping `OrganisationDetailsExtensions.ToDetailsResponse` and the query `PostgresOrganisationService.OrganisationWithCurrentAddresses`, which loads the organisation type and the current addresses.
- **Versioning (spec 0004), authentication and scopes:** `.WithApiVersions(2)`, `PolicyNames.Read` for reads.
- **Errors and the README (spec 0011):** a v2 problem details body carries the CDP request id as `traceId`, and `/openapi/v2.json` lists it in every error schema. The README no longer has an "API v2" section: the behaviour of an endpoint is described in `/openapi/v2.json` and in its spec.
- **Time:** `TimeProvider` is registered and used for timestamps. Nothing works out a calendar date, and nothing uses a time zone. The production image (Alpine) has no time zone data.

Who benefits:

- **Manage Account:** displays the current subsidiaries of an organisation (the consumer the Confluence page names).
- **RPD Submit Data and the other W&CE services:** read the group they wrote with MAV-18 from the same store.

Two things in the story are read differently here (Decisions):

- "As this endpoint already exists all solutions built will need to be versioned": no v1 endpoint has this path, so it is a new v2-only endpoint.
- Which links count: the add of spec 0010 treats a link as current by `valid_to` alone. This read also looks at `valid_from`, so the two endpoints answer differently for a joiner date in the future ("Effects on the add").

## Proposed Solution

Add a v2-only `GET /organisations/{id}/subsidiaries/{service}`. It checks that the organisation exists, finds its links in the service that are active today, and returns each subsidiary organisation once, in the shape `GET /organisations/{id}` already returns. "Today" is the calendar date in London. An organisation with no active link gets `200` with an empty list.

### The request

`GET /organisations/{id}/subsidiaries/{service}` with `Accept: application/vnd.defra.waste-organisations+json; version=2` and credentials with the `read` scope. No body and no query parameters.

| Part | Rule |
|---|---|
| `id` | The id of the parent organisation, on the route constraint `{id:guid}` |
| `service` | A code from `WasteServiceCodes.All`, which holds `rpd` only, on the route constraint `{service:wasteService}`. Matched without regard to case, so `RPD` is accepted |

### The response

`200 OK`, `Content-Type: application/json`:

```json
{
  "subsidiaries": [
    {
      "id": "0199c0f6-1f7a-7c8e-9f3a-5b2d8c4e7a10",
      "name": "Acme Waste Ltd",
      "tradingName": "Acme",
      "companiesHouseNumber": "12345678",
      "regulatorNation": "GB-ENG",
      "organisationType": "LTD",
      "addresses": [
        {
          "addressTypes": ["REGISTERED"],
          "addressLine1": "Unit 4, Mill House",
          "townOrCity": "Testville",
          "postcode": "AB1 2CD",
          "countryIso": "GB"
        }
      ]
    }
  ]
}
```

- One item for each direct subsidiary with an active link, in ascending order of `id`. An organisation is listed once, also when two of its links are active.
- Each item is an `OrganisationDetailsResponse`, the item of `GET /organisations/{id}`: `id`, `name`, `tradingName`, `companiesHouseNumber`, `regulatorNation`, `organisationType` and `addresses` (the current addresses, an empty array when there is none). A member with no value is left out, as on that endpoint, and `validTo` appears only for an organisation that has one.
- The item has no `externalOrganisationId`, `externalSubsidiaryId` or `joinerDate` (Decisions, "External ids" and "No `joinerDate`, no paging").
- An organisation with no active link gets `{ "subsidiaries": [] }`.

### Which links are returned

A link is active on a date when its `valid_from` is that date or earlier, and its `valid_to` is empty or later than that date:

| Link | Returned |
|---|---|
| `valid_from` in the past, no `valid_to` | Yes |
| `valid_from` today, no `valid_to` | Yes |
| `valid_from` tomorrow or later (a joiner date in the future) | No, until that date |
| `valid_to` tomorrow or later, `valid_from` today or earlier | Yes |
| `valid_to` today | No |
| `valid_to` in the past | No |
| `valid_from` and `valid_to` the same date (a joiner date that was corrected, spec 0010) | Never |

Only links whose `parent_organisation_id` is the `id` of the path and whose `service` is the service of the path count. A subsidiary of a subsidiary is not returned: the read goes one level down and no further.

### Today in London

"Today" is the calendar date in the time zone `Europe/London`, not the UTC date: between midnight and 01:00 in London during British Summer Time the two differ.

- A new `ILondonClock` with `LondonClock` (`src/Api/Utils/LondonClock.cs`) has one member, `DateOnly Today`. It takes `TimeProvider`, looks the zone up once in its constructor with `TimeZoneInfo.FindSystemTimeZoneById("Europe/London")`, and converts `TimeProvider.GetUtcNow()` to that zone.
- It is registered as a singleton in `Program.cs` and resolved once before the app runs, so an image without the zone stops at start-up with `TimeZoneNotFoundException` and not at the first request.
- The production stage of the `Dockerfile` adds the Alpine package `tzdata` to its `apk add` line. The build stage runs `Api.Tests`, which look the zone up: if the development image has no time zone data those tests fail in the Docker build, and the same package is then added to the build stage, as root, switching back to the `dotnet` user.
- No `TZ` variable is set: the container's clock stays on UTC, and no code reads local time.

### Outcomes and errors

| Case | Status | Body |
|---|---|---|
| `id` is not a GUID, or `service` is not in `WasteServiceCodes.All` | `404` | Empty, from routing, with or without credentials (Jira Scenarios 4 and 7) |
| `version=2` is not requested: no `Accept` version, or `version=1` | `404` | Empty, from routing: v1 has no endpoint on this path |
| No or invalid credentials | `401` | Empty (Jira Scenario 5) |
| Credentials without the `read` scope | `403` | Empty (Jira Scenario 6) |
| A version above 2, or a malformed one | `406` | `detail: "Unsupported API version"` (spec 0004) |
| No `organisation` row has the path `id` | `404` | Empty (Jira Scenario 3) |
| The organisation has no active link in the service | `200` | `{ "subsidiaries": [] }` (Jira Scenario 2) |
| The organisation has active links in the service | `200` | The list (Jira Scenario 1) |
| An unexpected failure | `500` | Problem details, as every other error |

The endpoint has no body and no query parameters, so it has no `400`. A `406` or `500` body carries `traceId` as spec 0011 decides; the empty `401`, `403` and `404` have none. This story changes nothing in that.

### Persistence

`ISubsidiaryService` gains `Task<IReadOnlyList<Organisation>?> GetAsync(Guid organisationId, string service, CancellationToken cancellationToken)`: null when no organisation has the id, otherwise the subsidiary organisations, which may be none (slice 2). From slice 4 `SubsidiaryService` takes `ILondonClock` as a third constructor parameter.

- **The date rule** (slice 4) is one expression, `SubsidiaryService.ActiveOn(DateOnly date)`: `link => link.ValidFrom <= date && (link.ValidTo == null || link.ValidTo > date)`. The query uses it, and the unit tests compile it, so the rule has one definition.
- **Reads**, untracked, through EF Core LINQ, two for a request whatever the number of subsidiaries: whether the parent exists (the look-up the add already has), then the organisations that have a link with this parent and service that is active on `ILondonClock.Today`, each with its organisation type and current addresses, ordered by `id`. The organisations are selected by "has such a link", so one with two links is read once. Slice 2 builds this read without the date condition, and slice 4 adds the condition to it.
- **The organisation query is shared.** `IQueryable<Organisation>.WithTypeAndCurrentAddresses()` (`src/Api/Data/Postgres/OrganisationQueryExtensions.cs`) holds the includes that `PostgresOrganisationService.OrganisationWithCurrentAddresses` has today; that method keeps its signature and calls it, and the list calls it too (slice 1).
- **Mapping.** `OrganisationDetailsExtensions.ToDetailsItem` builds one `OrganisationDetailsResponse`; `ToDetailsResponse` wraps it as before (slice 1). `SubsidiaryExtensions.ToSubsidiariesResponse` builds the `GetSubsidiariesResponse` from the organisations, in the order given (slice 2).

Nothing is written to Postgres or MongoDB. The read adds no log entry of its own: names and addresses are never logged.

### Effects on the add

The add of spec 0010 is not changed, and spec 0010 is not edited. Three things follow from the two rules standing side by side:

- **A joiner date in the future.** The add returns `201` and treats the link as current at once, so the subsidiary cannot be added to another parent; this read does not list it until the joiner date.
- **A joiner date moved later.** The add ends the stored link on the new date and stores a new one from it. This read lists the subsidiary from the old link until that date, then from the new one, with no day on which both or neither is active.
- **A joiner date moved earlier.** The old link has the same date in both columns and is never listed; the new link is listed from its date.

### Code layout

| Path | Slice | Change |
|---|---|---|
| `src/Api/Data/Postgres/OrganisationQueryExtensions.cs` | 1 | New: `WithTypeAndCurrentAddresses()` |
| `src/Api/Services/PostgresOrganisationService.cs` | 1 | `OrganisationWithCurrentAddresses(Guid id)` calls the shared query; signature and SQL unchanged |
| `src/Api/Mapping/OrganisationDetailsExtensions.cs` | 1 | New `ToDetailsItem`; `ToDetailsResponse` wraps it |
| `src/Api/Utils/LondonClock.cs` | 3 | New: `ILondonClock` and `LondonClock` |
| `src/Api/Program.cs` | 3 | The clock registered and resolved before the app runs. The endpoint needs nothing new registered |
| `Dockerfile` | 3 | `tzdata` in the production stage, and in the build stage if its tests need it |
| `doc/constraints.md` | 2, 3 | Slice 2: the "Code" bullet on `OrganisationResponse` and `OrganisationDetailsResponse` is replaced by the decision "Item shape". Slice 3: "Containers and the local stack" says that the production stage adds `tzdata`, with the date and the reason |
| `src/Api/Dtos/GetSubsidiariesResponse.cs` | 2 | New envelope: `subsidiaries`, an array of `OrganisationDetailsResponse` |
| `src/Api/Endpoints/Organisations/Subsidiaries/Get.cs` | 2, 4 | `MapSubsidiariesGet`: `MapGet("/organisations/{id:guid}/subsidiaries/{service:wasteService}", Handle)` with `.WithName("GetSubsidiaries")`, `.WithTags("Subsidiaries")`, summary and description, `.Produces<GetSubsidiariesResponse>()`, `.Produces(404)`, `.ProducesProblem(500)`, `.RequireAuthorization(PolicyNames.Read)` and `.WithApiVersions(2)`. The handler finds the service code as `Post.cs` does, calls `GetAsync` once and returns `200` or `404`. Slice 4 adds one sentence to the description: the date rule and the London date |
| `src/Api/Services/ISubsidiaryService.cs`, `SubsidiaryService.cs` | 2, 4 | Slice 2: `GetAsync`, and the look-up of the parent's subsidiaries as a `protected virtual` method, as the look-ups of the add are. Slice 4: `ActiveOn`, the clock in the constructor, and the date condition added to that look-up |
| `src/Api/Mapping/SubsidiaryExtensions.cs` | 2 | `ToSubsidiariesResponse` |
| `src/Api/Endpoints/Endpoints.cs` | 2 | `MapSubsidiariesGet()` |

No v1 endpoint, DTO, service or Mongo index changes. No changelog file and no NuGet package is added. The README is not changed (Decisions, "README"). A comment that records one of these decisions points at "spec 0012, Decisions".

### OpenAPI

`/openapi/v2.json` gains `GET /organisations/{id}/subsidiaries/{service}`: the two path parameters, with the `service` values the existing schema transformer gives any parameter on the `wasteService` constraint, the `200` schema `GetSubsidiariesResponse`, the `404`, and the `Accept` header and `406` that `AcceptHeaderOperationTransformer` adds. The operation's summary and description say what the endpoint returns, since the README no longer does: in slice 2 the direct subsidiaries of the organisation in the service, and from slice 4 the date rule and that "today" is the date in London. `OpenApiTests.OpenApiV2_VerifyAsExpected` is re-verified in slice 2, and in slice 4 for the description, each time after its diff is read; the schema `OrganisationDetailsResponse` does not change. `/openapi/v1.json` does not change.

### Tests

`*.verified.*` snapshots are frozen artefacts. The only existing snapshot that changes on purpose is `OpenApiTests.OpenApiV2_VerifyAsExpected`, in slices 2 and 4. Test data is synthetic. Integration tests create their organisations through the v2 `POST /organisations` and their links through the v2 add, or through `PostgresDbContext` for a row the add cannot produce (a `valid_to` with no replacement).

| Project | Slice | Test |
|---|---|---|
| `Api.Tests`, `Api.IntegrationTests` (existing) | 1 | `OrganisationDetailsExtensionsTests`, `GetDetailsTests` with its snapshot, both `PostgresOrganisationServiceTests` and `GetOrganisationDetailsTests` pass with no edit |
| `Api.Tests` (`Services/SubsidiaryServiceTests.cs`) | 2 | `GetAsync`: a missing parent gives null and reads no subsidiaries; a stored parent reads the subsidiaries of that parent and service and returns them; no subsidiaries gives an empty list. `SubsidiariesOf`: its SQL names the parent, the service and the `id` order (Decisions, "Look-up shape") |
| `Api.Tests` (`Mapping/SubsidiaryExtensionsTests.cs`) | 2 | `ToSubsidiariesResponse` keeps the order given, gives an empty array for none, and each item equals `ToDetailsItem` of its organisation |
| `Api.Tests` (new `Endpoints/Organisations/Subsidiaries/GetTests.cs`, with a substitute `ISubsidiaryService`) | 2 | Two organisations: `200` and a Verify snapshot of the body, which has no `externalOrganisationId`, `externalSubsidiaryId` or `joinerDate`. An empty list: `200` and `{ "subsidiaries": [] }`. Null: `404`, empty. No credentials: `401`. A write-only client: `403`. No version and `version=1`: `404`. `version=3`: `406`. `dwt` and an id that is not a GUID: `404`, with and without credentials. `RPD`: the service is called with `rpd` |
| `Api.Tests` (`Endpoints/OpenApi/OpenApiTests.cs`) | 2, 4 | v2 snapshot re-verified: the operation in slice 2, its description in slice 4; v1 snapshot unchanged |
| `Api.IntegrationTests` (new `Scenarios/GetSubsidiariesTests.cs`) | 2 | Against Postgres, with every joiner date ten days or more in the past, so that each case stays true once slice 4 adds the date rule. A parent with two subsidiaries: `200`, both, in `id` order, each with its type and addresses as its own `GET /organisations/{id}` gives them. A joiner date moved later: the subsidiary is listed once. A subsidiary of a subsidiary is not listed under the top organisation, and is listed under its own parent. The subsidiaries of another parent are not listed. A parent with no link: `200` and an empty list. An unknown parent, `dwt`, no credentials, a write-only client, no `version=2` and `version=3`: one case each |
| `Api.Tests` (new `Utils/LondonClockTests.cs`, with `FakeTimeProvider`) | 3 | `Today` for 23:30 UTC on 15 January 2026 is 15 January; on 30 June 2026 it is 1 July; on 28 March 2026 it is 28 March and on 29 March 2026 it is 30 March (the clocks go forward on 29 March); on 24 October 2026 it is 25 October and on 25 October 2026 it is 25 October (the clocks go back on 25 October); for 12:00 UTC it is the UTC date |
| `Api.Tests` (`StartupTests.cs`) | 3 | The host starts and gives an `ILondonClock` |
| `Api.IntegrationTests` (existing `Scenarios/HealthTests.cs`, no edit) | 3 | The API built from the `Dockerfile` starts in Compose, which it cannot do without the zone |
| `Api.Tests` (`Services/SubsidiaryServiceTests.cs`) | 4 | `ActiveOn`, compiled: every row of "Which links are returned". `GetAsync` reads the subsidiaries for the date the clock gives. The existing tests of the add change only where they build the service |
| `Api.IntegrationTests` (`Scenarios/GetSubsidiariesTests.cs`) | 4 | Added cases, with dates ten days either side of today so that no case depends on the hour it runs: a subsidiary with a joiner date in the future is not listed; a link with a `valid_to` in the past is not listed, and one with a `valid_to` in the future is; a parent whose only link is not active gets an empty list. The cases of slice 2 pass with no edit |
| `Api.V1.Tests` | all | No test or snapshot changes; every test passes as it is |

### Work breakdown

Four pull requests, one per seam (author, 7 December 2026): a refactor of the existing read, one organisation's subsidiaries end to end, the London date, and the rule for which links are returned. The work has no change to stored data. Slice 2 carries seven criteria and is not cut further: criteria 5 to 8 come from the endpoint's own declaration (its route constraints, its policy, its version and its OpenAPI operation), which cannot be released after the endpoint, and criteria 3 and 4 are results of the one query that criterion 1 needs. Criterion 12 holds for every slice.

| Slice | Work | Criteria | Size | Verified by |
|---|---|---|---|---|
| 1 | Refactor, no behaviour change. "Persistence", the two bullets marked slice 1: `OrganisationQueryExtensions.WithTypeAndCurrentAddresses` with `OrganisationWithCurrentAddresses` calling it, and `ToDetailsItem` with `ToDetailsResponse` wrapping it. Stops there: nothing new calls either yet, and `GET /organisations/{id}` answers as before | 11 | `well within the guide` | Unit (`Api.Tests`): `OrganisationDetailsExtensionsTests`, `GetDetailsTests` with its snapshot and `PostgresOrganisationServiceTests` pass with no edit. Integration (`Api.IntegrationTests`): `PostgresOrganisationServiceTests` and `GetOrganisationDetailsTests` pass with no edit |
| 2 | One organisation's subsidiaries, end to end. "The request", "The response", "Outcomes and errors", "Persistence" without the date rule, and "OpenAPI": `GetSubsidiariesResponse`, `Get.cs`, `GetAsync`, `ToSubsidiariesResponse`, `MapSubsidiariesGet()`, the v2 OpenAPI snapshot and the "Code" bullet of `doc/constraints.md`. Stops there: every link of the organisation in the service is returned whatever its dates, so a subsidiary with a joiner date in the future or an ended link is listed, until slice 4 adds the rule | 1, 3 to 8 | `over the guide: about 950 lines, of which about 270 move the stored-organisation test builder into shared test helpers, so the new tests reuse it rather than copy it (duplicated new code is limited by the Sonar gate)` | The statuses and the body: unit, `GetTests` in `Api.Tests` holds every case; one case each in `GetSubsidiariesTests` (`Api.IntegrationTests`) proves the wiring. The mapping: unit, `SubsidiaryExtensionsTests`. Direct subsidiaries only, another parent's subsidiaries, one item for two links and the empty list: integration, `GetSubsidiariesTests`, since they are results of the query against the stored rows. The contract: `OpenApiTests` in `Api.Tests` |
| 3 | The London date. "Today in London": `ILondonClock` and `LondonClock`, its registration and the start-up look-up, `tzdata` in the `Dockerfile`, and the "Containers and the local stack" line of `doc/constraints.md`. Stops there: nothing reads the clock yet, so no endpoint behaves differently | 9, 10 | `well within the guide` | The date: unit, `LondonClockTests` in `Api.Tests` holds every case. The wiring: `StartupTests` in `Api.Tests`. The real image: `HealthTests` in `Api.IntegrationTests` against Compose, with no edit |
| 4 | Which links are returned. "Which links are returned" and the date rule of "Persistence": `ActiveOn`, `ILondonClock` in `SubsidiaryService`, the date condition added to the look-up of slice 2, and the sentence of the endpoint's description for the rule and the London date. It completes slice 2: from here only active links are returned | 2 | `well within the guide` | The rule: unit, `SubsidiaryServiceTests` in `Api.Tests` holds every row of the table and proves that the date comes from the clock. The query: integration, the added cases of `GetSubsidiariesTests`, one each side of today for `valid_from` and for `valid_to`; the cases of slice 2 pass with no edit. The description: `OpenApiTests` in `Api.Tests` |

## Acceptance Criteria

- [ ] 1. A v2 `GET /organisations/{id}/subsidiaries/rpd` with the `read` scope, for a stored organisation with subsidiaries, returns `200` and a `subsidiaries` list with one item for each subsidiary, in ascending order of `id`; each item has the members and values that `GET /organisations/{id}` returns for that organisation, and no `externalOrganisationId`, `externalSubsidiaryId` or `joinerDate`; `RPD` in the path gives the same result (Jira Scenario 1).
- [ ] 2. A link is returned when its `valid_from` is today or earlier and its `valid_to` is empty or later than today: a joiner date in the future, a `valid_to` of today, a `valid_to` in the past and a link with the same date in both are not returned; a `valid_from` of today and a `valid_to` of tomorrow are; an organisation whose links are all not active gets an empty list; the endpoint's description in `/openapi/v2.json` states the rule and that "today" is the date in London (Jira Scenario 1).
- [ ] 3. Only direct subsidiaries of the organisation of the path are returned: a subsidiary of a subsidiary and the subsidiaries of another organisation are not; a subsidiary whose joiner date was moved is listed once (Jira Scenario 1).
- [ ] 4. A stored organisation with no link in the service returns `200` with `{ "subsidiaries": [] }` (Jira Scenario 2).
- [ ] 5. An `id` that no organisation has returns `404` with an empty body (Jira Scenario 3); an `id` that is not a GUID and a `service` other than `rpd` return `404` with an empty body, with or without credentials (Jira Scenarios 4 and 7).
- [ ] 6. No or invalid credentials return `401`, and credentials without the `read` scope return `403`, both with an empty body (Jira Scenarios 5 and 6).
- [ ] 7. A request without `version=2` returns `404` with an empty body; a version above 2 returns `406`.
- [ ] 8. `/openapi/v2.json` describes the endpoint with its `200`, `404` and `406` responses and the `service` values, and its `OrganisationDetailsResponse` schema is unchanged; `/openapi/v1.json` is unchanged.
- [ ] 9. `ILondonClock.Today` is the calendar date in London: 23:30 UTC on a day in British Summer Time is the next day, 23:30 UTC on a day in winter is the same day, and the days the clocks change give the date a London calendar shows (Jira Scenario 1, "today").
- [ ] 10. The API built from the `Dockerfile` starts with the zone `Europe/London` available, and the zone is looked up at start-up, not at the first request.
- [ ] 11. After the refactor of slice 1, `GET /organisations/{id}` returns what it returned before: its unit tests, its snapshot and its integration tests pass with no edit.
- [ ] 12. After every slice, `Api.V1.Tests` passes with no test or snapshot changed, the full gate passes, and no NuGet package or changelog file is added.

## Out of Scope

- `externalOrganisationId` and `externalSubsidiaryId` in the item: nothing generates them until MAV-65 and MAV-66 (Decisions, "External ids").
- `joinerDate`, the link's dates or a `status` in the item, paging, a limit, sorting and filters, and a date parameter that asks for the subsidiaries on another day.
- More than one level: a subsidiary's own subsidiaries are not returned, nested or flat.
- Refusing a second level when a subsidiary is added: a change to the add, to be done under MAV-18 with a spec of its own (Decisions, "One level"). This story changes nothing in the add.
- The subsidiaries of several organisations in one call (MAV-20), and removing a subsidiary (MAV-23).
- Subsidiaries on `GET /organisations/{id}`, and the parent of an organisation.
- Services other than `rpd`.
- A message body on `401`, `403` or `404`.
- Concurrency rules: the endpoint only reads, and a read during an add sees the rows committed before it.
- Setting the container's own time zone: only the code that needs the London date uses the zone.

## Decisions

| Topic | Decision |
|---|---|
| Version | A new v2-only endpoint. The story's "as this endpoint already exists all solutions built will need to be versioned" does not apply: no v1 endpoint has this path, as spec 0010 found for the add |
| Which links | A link is returned when its `valid_from` is today or earlier and its `valid_to` is empty or a later date (author, 7 December 2026, in three answers that day: first "empty, today or a future date" for `valid_to`, then "`validFrom` today or earlier", then "`valid_to` can be null or a future date"). Jira Scenario 1 says so |
| The add's "current link" | Spec 0010 treats a link as current by `valid_to` alone, for the add. That rule is not changed and spec 0010 is not edited. This read uses its own rule, so the two differ for a joiner date in the future, which spec 0010 named as a risk ("Effects on the add") |
| `valid_to` is not included | A link is not returned on its `valid_to` date. This fits the add, which ends a replaced link on the date the new one starts: no day has both links or neither. Spec 0010 left to MAV-23 what `valid_to` means for a subsidiary that leaves; that story now has this rule to meet: a subsidiary is no longer listed on its `valid_to` date |
| Today | The calendar date in London (author, 7 December 2026: "use London timezone"), from `ILondonClock`, never `DateTime.UtcNow` or the server's local time |
| Time zone data | The production image gets the Alpine package `tzdata`, and the code looks up `Europe/London` (author, 7 December 2026), in preference to holding the UK clock-change rule in code or adding a package with its own zone data. It is a deviation from the CDP template and from the stack rule, which allows curl as the only addition to the runtime image; `doc/constraints.md` already records ICU as one, and slice 3 records this one there with its date and reason. The image needs the package at run time, so it carries it. The zone is looked up at start-up, so a missing zone stops a deployment and never fails a request |
| One level | Direct subsidiaries only (author, 7 December 2026: "No nesting subsidiaries, only one level"; then "Get only is fine for MAV-19. We will do a change (refuse) for it on MAV-18"). The add still accepts a second level until that change, and such links are stored but not returned under the top organisation |
| Once | An organisation is one item whatever the number of its active links. The add cannot store two active links for one subsidiary and one parent, but a row can be changed in the database, and MAV-23 may end a link on a future date |
| Empty list | `200` with an empty `subsidiaries` list for an organisation with no active link (author, 7 December 2026: "200 is fine with empty list"); `404` is for an organisation that does not exist |
| Envelope | `GetSubsidiariesResponse` with `subsidiaries`, as the Confluence page shows and as the endpoint's name, `GetSubsidiaries`, gives it |
| Item shape | Each item is an `OrganisationDetailsResponse` (author, 7 December 2026): the Confluence item has its members. This is the decision `doc/constraints.md` left to "the next v2 endpoint that returns an organisation": `OrganisationDetailsResponse` is the general v2 organisation item, `OrganisationResponse` stays the item of the create, and neither is renamed, so no schema name changes in `/openapi/v2.json` for a client generated from it. Slice 2 replaces that bullet of `doc/constraints.md`. Spec 0006, which introduced the two types, is not edited. The item carries the organisation's `validTo` when it has one; nothing sets it today |
| External ids | Left out of each item (author, 7 December 2026: "leave them empty", confirmed as "left out" in Jira Scenario 1 that day). The response type declares neither member. `organisation` has no external id column, and `external_subsidiary_id` is never set. MAV-65 and MAV-66 generate the ids, and the story that returns `externalSubsidiaryId` decides the item type, since that id belongs to the link and not to the organisation |
| No `joinerDate`, no paging | The Confluence response has neither, and no source asks for them |
| Order | Ascending `id` (this spec, 7 December 2026, for the author to confirm at review): no source gives an order, and a stable one keeps the result the same between calls. The ids are UUIDv7, so it is the order in which the organisations were created |
| Error bodies | `401`, `403` and `404` are empty, and an `id` that is not a GUID or an unknown service is a `404` from routing, as specs 0005, 0006 and 0010 decided for v2. The story's scenarios asked for messages and a `400` until 7 December 2026. A `406` or `500` body has the `traceId` of spec 0011; this story adds no error body of its own |
| Scope | The `read` scope, as on `GET /organisations/{id}` |
| No `400` | The endpoint has no body and no query parameters. The two path values are checked by their route constraints, which give the empty `404` of an unmatched route |
| README | Not changed. Since spec 0011 the README gives an overview of the service and has no "API v2" section; an endpoint's behaviour is in `/openapi/v2.json` and in its spec. So the summary and description of the operation say what this endpoint returns, and slice 4 adds the date rule to them |
| Where the read lives | `ISubsidiaryService`, which owns the links, not `IPostgresOrganisationService`. In slice 4 its constructor gains `ILondonClock`, so the tests of the add change where they build the service, and nowhere else |
| One rule, one definition | `ActiveOn` is an expression, so the query and the unit tests use the same rule: the full set of dates is proved in `Api.Tests`, which is the only coverage Sonar counts, and `Api.IntegrationTests` proves that Postgres applies it |
| Shared read | The includes and the item mapping of `GET /organisations/{id}` are shared, not copied. The need is confirmed and not a guess at later reuse: "Item shape" makes the two endpoints return the same item, so one mapping keeps them the same, and a copy would be duplicated new code, which the Sonar gate limits. Nothing wider is abstracted: no generic read service and no base type |
| Look-up shape | The query is `SubsidiaryService.SubsidiariesOf(Guid parentId, string service)`, a protected `IQueryable<Organisation>` as `CurrentLinks` is, and the `protected virtual` look-up `FindSubsidiariesAsync` runs it (plan of slice 2, 8 December 2026). A unit test reads the SQL of `SubsidiariesOf`, as the `CurrentLinks_*` tests read theirs, so that the query is new code `Api.Tests` covers (`doc/constraints.md`, "Tests"); what the query returns from stored rows stays in `Api.IntegrationTests` |
| Second level in tests | The integration case for a subsidiary of a subsidiary stores the second-level link through `PostgresDbContext`, not through the add (plan of slice 2, 8 December 2026). Spec 0013 makes the add refuse that link and can merge before or after this slice (Dependencies), so the case holds in either order. This is an assumption made while planning, for the author to confirm at review |
| Build stage image | Not changed (plan of slice 3, 9 December 2026). The development image extends `mcr.microsoft.com/dotnet/sdk` on Alpine, and that image installs `tzdata`, so `LondonClockTests` find the zone in the Docker build. The fallback of "Today in London" applies only if that build shows otherwise |
| Clock and start-up tests | Two cases beyond the Tests table (plan of slice 3, 9 December 2026). `LondonClockTests` also moves the time past midnight in London on one clock and expects the next date, so a clock that keeps its first date fails. `StartupTests` also registers an `ILondonClock` that counts how often it is built, starts the host with no request, and expects one: asking the host for the clock proves the registration, but not the look-up at start-up of criterion 10. This is an assumption made while planning, for the author to confirm at review |
| Date in `doc/constraints.md` | The line on `tzdata` carries 7 December 2026, the date of the decision "Time zone data", and not the date the slice is built (plan of slice 3, 9 December 2026) |
| Date in the look-up | From slice 4 `SubsidiariesOf` and `FindSubsidiariesAsync` take the date as a third parameter, and `GetAsync` reads `ILondonClock.Today` once and passes it, so one request uses one date (plan of slice 4, 9 December 2026). `SubsidiariesOf` first builds the links of the parent and service with `.Where(ActiveOn(date))` as a query of its own, then selects the organisations that have one of them: the expression goes to `Where` as it is, and is not called inside another lambda that EF Core must translate. `ActiveOn` is `protected static`, and the test subclass compiles it, as it reads the SQL of the protected queries. The unit tests give the service a clock fixed on 1 July 2026, which is not the day the tests run, so a read that takes its date from anywhere else fails |
| Description sentence | Slice 4 adds this sentence to the endpoint's description (plan of slice 4, 9 December 2026, reworded at review on 9 December 2026): "Returns the subsidiaries of the organisation of the path in the waste service of the path. A subsidiary is returned only while its link is active: its joinerDate is today or earlier, and the link has not ended on or before today, where today is the calendar date in London." It names `joinerDate`, the member a consumer sent on the add, and no column, and it says "has not ended" rather than "end date", since a consumer never sends or sees one. "Direct" is dropped here and from the description of the `subsidiaries` member of `GetSubsidiariesResponse`, since the add refuses a link under a subsidiary (spec 0013) |
| Dates in the integration cases | "Today" in the added cases of `GetSubsidiariesTests` is the UTC date of the machine that runs them, and every date is ten days or more from it, so the day's difference from London cannot change a result (plan of slice 4, 9 December 2026). The joiner date in the future is stored through the add; the links with a `valid_to` are stored through `PostgresDbContext`. One case holds both sides of `valid_to`: two subsidiaries of one parent, one link that ended ten days ago and one that ends in ten days. This is an assumption made while planning, for the author to confirm at review |
| Slices | Four, one for each seam the work has (author, 7 December 2026): the refactor, the path end to end, the London date and the date rule. The path comes before the rule, so that the rule and its tests land whole in one pull request; the clock comes before the rule, which reads it. An earlier draft of this spec had three slices, with the path and the rule in one; it was not yet reviewed, so it was edited in place |
| Jira wording | The story's scenarios were rewritten on 7 December 2026 and match this spec: Scenario 1 (the list, the date rule, direct subsidiaries, London, no external ids), Scenario 2 (no subsidiaries, new), Scenarios 3 to 7 (empty bodies, `404` for an id that is not a GUID, `403`, an unsupported service) |

## Open Questions

None. The five questions of the review of 7 December 2026 were answered by the author that day (Decisions, "Which links", "External ids", "One level", "Empty list" and "Today"). "Order" is this spec's own choice and is confirmed or changed at its review.

## Dependencies

- MAV-18 (spec 0010), merged: the table, the service, the service codes and the route constraint this story reads through. MAV-12 (spec 0006) and MAV-42 (spec 0007), merged: the item and its addresses. Spec 0011, merged on 7 December 2026: the `traceId` of v2 errors and the README without endpoint detail.
- The slices are built in order. Slice 2 needs the shared read of slice 1, and slice 4 needs the read of slice 2 and the clock of slice 3. Slice 4 should follow slice 2 closely (Risks).
- MAV-65 and MAV-66 (Backlog) generate the external ids. MAV-20 reads subsidiaries in bulk. MAV-23 removes a subsidiary.
- The change to the add that refuses a second level (under MAV-18) is separate and can land before or after this story.

## Risks

| Risk | Level | Mitigation |
|---|---|---|
| Between slices 2 and 4 the list holds every link of the organisation, also one with a joiner date in the future and one that has ended | Low | No service consumes v2 yet; slices 3 and 4 follow directly; the pull request of slice 2 says so in "How to test" |
| The development image has no time zone data either, so the unit tests of the clock fail inside the Docker build | Low | The failure is immediate and named; slice 3 then adds `tzdata` to the build stage as well ("Today in London") |
| A consumer adds a subsidiary with a joiner date in the future, gets `201`, and does not find it in the list | Low | "Effects on the add" says so, and from slice 4 the endpoint's description in `/openapi/v2.json` states the rule; no service consumes v2 yet |
| A joiner date moved later as a correction still lists the subsidiary from the old date, because the add keeps the old link until the new date | Low | It is what the stored history says; a consumer that needs a correction to remove the earlier period needs a change to the add, not to this read |
| An organisation with very many subsidiaries gets one large response: there is no paging or limit | Low | The read is two queries whatever the number; a limit or paging can be added later without a schema change; MAV-71 is about a limit on the add |
| The item cannot carry `externalSubsidiaryId` without changing `GET /organisations/{id}` too, since both use `OrganisationDetailsResponse` | Low | Decisions, "External ids": the story that returns the id derives an item for this endpoint; until then the shapes are the same |
| A second level of subsidiaries stored before the add refuses it is invisible from the top organisation | Low | It is visible under its own parent; the change to the add decides what happens to such links |
| A request near midnight in London gets the list of one day or the next | Low | The date is read once for each request, so a response never mixes two days |

## Notes

- Branches: `MAV-19-retrieve-subsidiaries-details-based-on-orgid-spec` for this spec, then `MAV-19-retrieve-subsidiaries-details-based-on-orgid-slice-1` to `-slice-4`.
- The file name spells "subsidiaries" in full; the story title has "subsidaries".
- Spec 0011 was merged on 7 December 2026, after the first draft of this spec. This spec was then checked against `main` and the rules again, and edited in place, as it was not yet reviewed: the README is no longer changed, the endpoint's description carries the behaviour, and error bodies follow spec 0011.
- The Confluence page is named by title and not linked: this repository is public.
- No pull request of this story has a changelog to apply. The pull request of slice 2 gives the `Accept` header and the `read` credentials in "How to test", and says that every link is listed until slice 4. The pull request of slice 3 says that the image must be rebuilt. The pull request of slice 4 gives the dates to use for a link that is listed and one that is not.
- Ids, names and addresses in the example are synthetic.
