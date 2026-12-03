# MAV-18: Add Subsidiaries to Organisation

| | |
|---|---|
| Type | Feature: a v2 `POST /organisations/{id}/subsidiaries/{service}` that links organisations already stored to a parent organisation as its subsidiaries in a service, and a schema change (`db.changelog-1.6.xml`) that adds the table `subsidiary`. The existing v2 endpoints and every v1 endpoint are unchanged |
| Priority | P2 (Medium), as Jira shows: the story is In Progress in MAV-10, and the stories that read subsidiaries (MAV-19, MAV-20) build on its table |
| Parent | MAV-10 Access to org data via Org API |
| Risk | Medium (see Risks): a subsidiary cannot change parent until MAV-23 is delivered, and the decision to store relationships here may be revisited |
| Source | Jira story MAV-18 as read on 30 November 2026 (context, business rules, the data model note, Scenarios 1 to 10; one comment, unanswered), after its Scenario 4 was rewritten as Scenarios 4 to 6, its last two scenarios were renumbered 7 and 8 and reworded, and Scenarios 9 and 10 and the data model note were added that day; the "Add Subsidiaries to Organisation" section of the Confluence page "Organisations API - waste-organisations" as read on 30 November 2026 (version 43, after its response was updated that day); the "Data payloads" table of "Access to org data via Org API" as read on 26 November 2026; the domain model on the Miro board (`uXjVHUfA4ZE=`, frame "Waste Organisation service", table SUBSIDIARY) as read on 30 November 2026, after the schema update of that day; the Manage Account architecture site as read on 27 November 2026 (ADR-003, ADR-011, ADR-016, ADR-159, "Data Structure View", "Waste Organisations API"); the Packaging EPR prototype flow "Manage subsidiaries (producer)" as read on 27 November 2026; the "Subsidiaries" section of the user-centred design Mural board "Manage Account - UCD board" (the UCD board: the session of 25 November 2026 on today's RPD journeys, their problems, helpdesk requests and user needs) as read on 27 November 2026; Slack messages from Darren Walker, undated, relayed by the author on 27 November 2026; the author's answers of 27 and 30 November 2026 recorded in Decisions; specs 0003, 0005, 0006, 0008 and 0009 |

## Problem/Opportunity

Packaging producers register as groups: a holding company reports for its subsidiaries. Those relationships live in the Azure account service today. The v2 Organisations API can store an organisation (spec 0005) and read it back (spec 0006), but it holds no relationship between two organisations, so it cannot yet be the source of truth for a group. MAV-18 adds the first relationship: which organisations are subsidiaries of which, per service.

What is already in place:

- **The v2 create and read:** `POST /organisations` and `GET /organisations/{id}` (specs 0005, 0006, 0007 and 0008), with `IPostgresOrganisationService` and the tables `organisation`, `address`, `organisation_address`, `organisation_type` and `address_usagetype`.
- **Versioning (spec 0004):** `.WithApiVersions(2)`, `ApiVersionMatcherPolicy` and `ApiVersioningMiddleware`.
- **Validation:** an endpoint filter and validator pair that keys every error by JSON path (`CreateOrganisationValidationFilter`, `CreateOrganisationRequestValidator`).
- **Schema:** changelogs 1.0 to 1.5 are published; the last tag is `v1.5.0`. No table holds a relationship between organisations. Spec 0003 left `subsidiary` out of scope.
- **Authentication:** Basic or JWT bearer, scopes from the ACL, `PolicyNames.Write` for writes.

Who benefits:

- **RPD Submit Data:** records the subsidiaries a registration submission reports, with the date each joined.
- **Meet Obligations and the calculators:** later read the group structure and its dates from one place (MAV-19, MAV-20).
- **Manage Account:** the group structure it will display comes from the same store.

Two things in the story are read differently here (Decisions):

- "Create and link a new subsidiary": the subsidiary is an organisation, created with `POST /organisations`. This endpoint links it.
- "As this endpoint already exists": no v1 endpoint has this path, so it is a new v2-only endpoint.

## Proposed Solution

Add a v2-only `POST /organisations/{id}/subsidiaries/{service}`. It validates the body, checks that the parent and every subsidiary organisation exist, stores one `subsidiary` row for each new link in one transaction, with the joiner date as the link's `valid_from`, and returns `201` with the links. A subsidiary already linked to this parent is not an error: the same joiner date changes nothing, and another joiner date ends that record and stores a new one. A subsidiary with a current link to another parent, or one that would close a circle, is refused with `409`. The questions the earlier drafts left open are answered (Decisions, "Answers of 30 November 2026").

### The request

`POST /organisations/{id}/subsidiaries/{service}` with `Accept: application/vnd.defra.waste-organisations+json; version=2`, `Content-Type: application/json` and credentials with the `write` scope.

| Part | Rule |
|---|---|
| `id` | The id of the parent organisation, on the route constraint `{id:guid}` |
| `service` | A code from `WasteServiceCodes.All`, which holds `rpd` only. Matched without regard to case, so `RPD` is accepted; stored as `rpd` |

```json
{
  "subsidiaries": [
    { "organisationId": "0199c0f6-1f7a-7c8e-9f3a-5b2d8c4e7a10", "joinerDate": "2026-09-01" },
    { "organisationId": "0199c0f6-2a3b-7d4e-8f5a-6c7d8e9f0a1b", "joinerDate": "2026-10-15" }
  ]
}
```

| Field | Required | Rule |
|---|---|---|
| `subsidiaries` | Yes | At least one item, with no upper limit. An `organisationId` appears in one item only |
| `organisationId` | Yes | A GUID: the id of a stored organisation, which becomes the subsidiary. Not the `id` of the path |
| `joinerDate` | Yes | A calendar date in the form `YYYY-MM-DD`: the date the subsidiary joined the parent, stored as the link's `valid_from`. No range is checked: no source gives one |

`organisationId` and `joinerDate` are bound as strings and checked by the validator, so a value in the wrong format is a validation error under its JSON path and not an unreadable body, as spec 0005 does for `organisationType`. Unknown members are ignored, as on the v2 create.

### The response

`201 Created` for every success, `Content-Type: application/json`, no `Location` header:

```json
{
  "subsidiaries": [
    { "organisationId": "0199c0f6-1f7a-7c8e-9f3a-5b2d8c4e7a10", "joinerDate": "2026-09-01", "status": "CREATED" },
    { "organisationId": "0199c0f6-2a3b-7d4e-8f5a-6c7d8e9f0a1b", "joinerDate": "2026-10-15", "status": "UPDATED" }
  ]
}
```

- One item for each item of the request, in request order, with the joiner date of its current link, which after a `201` is the `joinerDate` sent.
- `externalSubsidiaryId` is added to an item when its link has an `external_subsidiary_id`, and omitted when it has none. This story stores none (Decisions, "External subsidiary id"), so the member is absent for every link the endpoint creates.
- A `201` means that every subsidiary of the request now has a current link to the parent with the joiner date sent. It is also the status when every item is `UNCHANGED` and nothing was stored (Decisions, "Status and `Location`").

`status` says what the call did for the item:

| `status` | Meaning |
|---|---|
| `CREATED` | The subsidiary had no current link, and one was stored |
| `UNCHANGED` | The subsidiary was already linked to this parent with this joiner date. Nothing was stored or changed |
| `UPDATED` | The subsidiary was already linked to this parent with another joiner date. That record was ended and a new one stored |

### Outcomes and errors

Checks run in this order. Nothing is stored or changed unless the request gets a `201`.

| Case | Status | Body |
|---|---|---|
| `id` is not a GUID, or `service` is not in `WasteServiceCodes.All` | `404` | Empty, from routing: the route constraints match no endpoint, with or without credentials (Jira Scenario 7) |
| `version=2` is not requested: no `Accept` version, or `version=1` | `404` | Empty, from routing: v1 has no endpoint on this path |
| No or invalid credentials | `401` | Empty (Jira Scenario 8) |
| Credentials without the `write` scope | `403` | Empty |
| A version above 2, or a malformed one | `406` | `detail: "Unsupported API version"` (spec 0004) |
| A `Content-Type` other than JSON | `415` | Framework default |
| Malformed JSON, a value of the wrong JSON type, or an empty body | `400` | Problem details with a `detail`, as the v2 create |
| `subsidiaries` missing or empty; `organisationId` missing, not a GUID, repeated, or equal to the path `id`; `joinerDate` missing or not a `YYYY-MM-DD` date | `400` | Validation problem details keyed by JSON path, for example `subsidiaries[1].joinerDate`. Every failing field is reported (Jira Scenarios 2 and 3). A repeated `organisationId` is reported under the later item |
| No `organisation` row has the path `id` | `404` | Empty (Jira Scenario 7) |
| No `organisation` row has an item's `organisationId` | `400` | Validation problem details with `subsidiaries[i].organisationId` for each such item: "No organisation has this id." |
| The subsidiary has no current link in the service | `201` | `CREATED`: a new link is stored (Jira Scenario 1) |
| The subsidiary has a current link to this parent with the same joiner date | `201` | `UNCHANGED`: no row is added or changed (Jira Scenario 4) |
| The subsidiary has a current link to this parent with another joiner date | `201` | `UPDATED`: that row is ended and a new one stored, as described below (Jira Scenarios 5 and 6) |
| The subsidiary has a current link to another parent in the service, or the link would close a circle | `409` | Problem details, below (Jira Scenarios 9 and 10) |
| An unexpected failure | `500` | Problem details, as every other error |

A current link is a `subsidiary` row with no `valid_to`. Its `valid_from` plays no part: a link whose joiner date is in the future is current too. A row with a `valid_to` is a past record and does not count. This endpoint ends a row only to replace it with one for the same parent, and no endpoint removes a subsidiary from its parent yet; a subsidiary whose every row is ended, which today is done in the database only, can be added again, to any parent.

A subsidiary is already linked when it has a current link to the parent of the path in the service of the path. The `joinerDate` sent is then compared with the `valid_from` of that row:

- **The same date:** nothing is written, and the row keeps its `updated_at`.
- **A later date:** the row is ended, with the `joinerDate` sent as its `valid_to`, and a new row is stored with that date as its `valid_from` and no `valid_to`.
- **An earlier date:** the row is ended, with its own `valid_from` as its `valid_to`, and a new row is stored with the `joinerDate` sent as its `valid_from` and no `valid_to`. The ended row then has the same date in both columns: it records a joiner date that was corrected.

In both cases the record stored before is kept, the subsidiary still has one current link, and no row has a `valid_to` before its `valid_from`.

A link would close a circle when the subsidiary is an ancestor of the parent in that service: walking up from the parent through current links reaches the subsidiary (ADR-003: no circular references, enforced at write time).

The `409` body lists every item that cannot be added:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.10",
  "title": "Subsidiaries cannot be added",
  "status": 409,
  "detail": "One or more subsidiaries cannot be added to this organisation.",
  "subsidiaries": [
    {
      "organisationId": "0199c0f6-2a3b-7d4e-8f5a-6c7d8e9f0a1b",
      "reason": "HAS_ANOTHER_PARENT",
      "parentOrganisationId": "0199c0f5-9d8c-7b6a-8e4d-3c2b1a0f9e8d"
    },
    { "organisationId": "0199c0f6-3b4c-7e5f-9a6b-7d8e9f0a1b2c", "reason": "CIRCULAR_RELATIONSHIP" }
  ]
}
```

- `HAS_ANOTHER_PARENT`: `parentOrganisationId` is the subsidiary's current parent, which the caller needs in order to end that link first.
- `CIRCULAR_RELATIONSHIP`: the link would close a circle.

An item with a current link to another parent is reported by that link and is not also checked for a circle; an item already linked to this parent is not a conflict and is not listed. As the `409` of the v2 create does (spec 0008), the body names ids and repeats no stored details. It has no `Location` header: a request can hold many subsidiaries, and no endpoint reads a link until MAV-19.

### Persistence

A new `ISubsidiaryService` with `SubsidiaryService` (`src/Api/Services`) holds the rules; `PostgresOrganisationService` is not extended. Its one method, `AddAsync(Guid organisationId, string service, IReadOnlyList<SubsidiaryToAdd> subsidiaries, CancellationToken cancellationToken)`, returns the outcome as a closed set of records, as `CreateOrganisationResult` does:

```csharp
public abstract record AddSubsidiariesResult;
public sealed record SubsidiariesAdded(IReadOnlyList<AddedSubsidiary> Subsidiaries) : AddSubsidiariesResult;
public sealed record AddedSubsidiary(Subsidiary Link, SubsidiaryStatus Status);
public sealed record ParentOrganisationNotFound : AddSubsidiariesResult;
public sealed record SubsidiaryOrganisationsNotFound(IReadOnlyList<Guid> OrganisationIds) : AddSubsidiariesResult;
public sealed record SubsidiaryConflicts(IReadOnlyList<SubsidiaryConflict> Conflicts) : AddSubsidiariesResult;
```

`SubsidiariesAdded` holds, for each request item in request order, its current link and what the call did: `Created`, `Unchanged` or `Updated`. `Unchanged`, `Updated` and `SubsidiaryConflicts` arrive with slice 3. The handler calls `AddAsync` once and matches the result.

- **Reads**, untracked, through EF Core LINQ: whether the parent exists; which of the requested ids exist (one query); the current links of the requested subsidiaries in the service (one query); and, for the circle check, the current parent of one organisation at a time, walking up from the parent.
- **Writes.** A `CREATED` item is one new `subsidiary` row (`parent_organisation_id` the parent, `child_organisation_id` the subsidiary, `service`, `valid_from` the joiner date, no `valid_to`, no `external_subsidiary_id`). An `UPDATED` item sets the `valid_to` of the current row, to the later of its `valid_from` and the joiner date sent, and adds one new row as for `CREATED`, which keeps the `external_subsidiary_id` of the row it replaces. An `UNCHANGED` item writes nothing. Ids are `Guid.CreateVersion7()`; `created_at` and `updated_at` come from `TimestampInterceptor`, and `valid_from` does not: the service sets it from the request.
- **One transaction, ended rows first.** `ux_subsidiary_current` is checked for each statement, so a new current row can be inserted only once the row it replaces has a `valid_to`. A request with an `UPDATED` item therefore saves twice inside one database transaction, the ended rows and then the new rows, so that the order does not depend on how EF Core orders the commands of one save. The transaction is opened through `Database.CreateExecutionStrategy()`: `EnableRetryOnFailure` is on, and its execution strategy rejects a transaction started outside it (the remark on `PostgresOrganisationService.CreateAsync`). A request without an `UPDATED` item is a single save.
- **Concurrency.** Two requests that add the same new link both miss the look-up, and the later save fails on `ux_subsidiary_current`. The service clears the change tracker and evaluates the whole request once more against the committed rows, so the later request gets the result it would have got had it arrived a moment later: `UNCHANGED` for the same joiner date, `UPDATED` for another, or the `409` for another parent. A second failure is thrown.

Nothing is written to MongoDB. One `Information` entry is logged for a success and one for a `409`, with the parent's id, the service and the number of items only.

### Schema: Liquibase changelog

A new file, `changelog/db.changelog-1.6.xml`, is included at the end of `changelog/db.changelog.xml`. No published changeset is edited. The table follows the Miro board as read on 30 November 2026, with the conventions of spec 0003 (snake_case, `text`, ids set by the application, `ON DELETE RESTRICT`, no database defaults) and the constraints in Decisions, "Beyond the board".

`subsidiary`: one row for each link between a parent and a subsidiary in a service.

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | `uuid` | No | Primary key. The board's `Id` |
| `parent_organisation_id` | `uuid` | No | The parent. `fk_subsidiary_parent_organisation` |
| `child_organisation_id` | `uuid` | No | The organisation that is the subsidiary. `fk_subsidiary_child_organisation` |
| `external_subsidiary_id` | `text` | Yes | The board's `ExternalSubsidiaryId`. Not written by this story |
| `service` | `text` | No | `ck_subsidiary_service`: `service IN ('rpd')` |
| `valid_from` | `date` | No | The joiner date: the `joinerDate` of the request |
| `valid_to` | `date` | Yes | Set when a new joiner date replaces the row: to that date, or to the row's own `valid_from` when that date is earlier. `ck_subsidiary_valid_to`: `valid_to IS NULL OR valid_to >= valid_from` |
| `created_at`, `updated_at` | `timestamptz` | No | |

`valid_from` and `valid_to` are `date` columns here, as on the board, and `timestamptz` on the tables of spec 0003 (Decisions, "Dates on the link"). The model has no `organisation_lifecycle` table (Decisions, "One table").

| Changeset | Change | Rollback |
|---|---|---|
| `1.6-create-subsidiary` | `createTable` | Automatic |
| `1.6-fk-...` (two) | The two foreign keys above, `onDelete="RESTRICT"` | Automatic |
| `1.6-ix-...` (two) | `ix_subsidiary_parent_organisation_id`, `ix_subsidiary_child_organisation_id` | Automatic |
| `1.6-ck-subsidiary-service` | `sql`: `CHECK (service IN ('rpd'))` | Drop the constraint |
| `1.6-ck-subsidiary-not-self` | `sql`: `CHECK (parent_organisation_id <> child_organisation_id)` | Drop the constraint |
| `1.6-ck-subsidiary-valid-to` | `sql`: `CHECK (valid_to IS NULL OR valid_to >= valid_from)` | Drop the constraint |
| `1.6-ux-subsidiary-current` | `sql`: `CREATE UNIQUE INDEX ux_subsidiary_current ON subsidiary (child_organisation_id, service) WHERE valid_to IS NULL;` One current parent for a subsidiary in a service | `DROP INDEX` |
| `1.6-tag-v1.6.0` | `tagDatabase` `v1.6.0` | Automatic |

Run `dotnet csharpier check .` locally after editing the changelog. If another story publishes changelog 1.6 first, this one takes the next number.

### Code layout

| Path | Slice | Change |
|---|---|---|
| `changelog/db.changelog-1.6.xml`, `db.changelog.xml` | 1 | As above |
| `src/Api/Data/Postgres/Entities/Subsidiary.cs` | 1 | New entity with its configuration. It is `ITimestamped` and not `IValidFrom`: `ValidFrom` and `ValidTo` are `DateOnly`, and the interceptor must not set `ValidFrom`. The unique filtered index is declared so the model matches the schema |
| `src/Api/Data/PostgresDbContext.cs` | 1 | `Subsidiaries`, the configuration, and the table named in the summary |
| `tests/Api.IntegrationTests/PostgresTestDataFixture.cs` | 1 | `subsidiary` added to the `TRUNCATE` (Decisions, "Test data clearing") |
| `doc/constraints.md` | 1 | "Tests": the bullet that lists the tables the Postgres integration tests empty names `subsidiary` (Decisions, "Test data clearing") |
| `src/Api/Data/Postgres/WasteServiceCodes.cs` | 1 | `Rpd = "rpd"` and `All`, beside `OrganisationTypeCodes`. A service added later is one entry and one changeset |
| `src/Api/Dtos/` | 2 | `AddSubsidiariesRequest` (`subsidiaries`), `SubsidiaryRequest`, `AddSubsidiariesResponse` (`subsidiaries`), `SubsidiaryResponse` (with `status`) |
| `src/Api/Dtos/Validation/AddSubsidiariesRequestValidator.cs` | 2 | The body rules of "Outcomes and errors", keyed by JSON path |
| `src/Api/Dtos/Validation/JsonPathValidator.cs`, `CreateOrganisationRequestValidator.cs` | 2 | The walk that runs the data annotations and the `IValidatableObject` rules of a node and keys each error by JSON path moves out of `CreateOrganisationRequestValidator` into `JsonPathValidator`, and both validators call it (Decisions, "Shared validation walk") |
| `src/Api/Data/Postgres/WasteServiceCodes.cs` | 2 | `Find`: the code that equals a value without regard to case, or null (Decisions, "Service code of the path") |
| `src/Api/Endpoints/Organisations/Subsidiaries/Post.cs` | 2 | `MapSubsidiariesPost`: `MapPost("/organisations/{id:guid}/subsidiaries/{service:wasteService}", Handle)` with `.WithName("AddSubsidiaries")`, `.WithTags("Subsidiaries")`, summary and description, `.Produces<AddSubsidiariesResponse>(201)`, `.ProducesValidationProblem()`, `.Produces(404)`, `.ProducesProblem(500)`, `.RequireAuthorization(PolicyNames.Write)`, `.WithApiVersions(2)`, `.DisableValidation()` and `.AddEndpointFilter<AddSubsidiariesValidationFilter>()`. Slice 3 adds `.ProducesProblem(409)` |
| `src/Api/Endpoints/Organisations/Subsidiaries/AddSubsidiariesValidationFilter.cs` | 2 | Runs the validator with the path `id`, so the handler sees a valid body only |
| `src/Api/Endpoints/Organisations/Subsidiaries/WasteServiceRouteConstraint.cs` | 2 | The inline constraint `wasteService`: matches a value in `WasteServiceCodes.All` without regard to case. Registered in `RouteOptions.ConstraintMap` |
| `src/Api/Endpoints/Organisations/Subsidiaries/AddSubsidiariesSchemaTransformer.cs` | 2 | v2 document: `format: uuid` and `format: date` on the two members, `minItems` 1 on `subsidiaries`, the `service` values and the `status` values |
| `src/Api/Mapping/SubsidiaryExtensions.cs` | 2 | Request items to `SubsidiaryToAdd`; each `AddedSubsidiary` to a response item with its `status` |
| `src/Api/Services/ISubsidiaryService.cs`, `SubsidiaryService.cs`, `AddSubsidiariesResult.cs` | 2, 3 | Slice 2: the parent and subsidiary look-ups and new links. Slice 3: the rules for a subsidiary that is already linked, the transaction, the circle check, `SubsidiaryConflicts` and the retry |
| `src/Api/Dtos/SubsidiaryConflictResponse.cs`, `src/Api/Dtos/AddSubsidiariesConflictResponse.cs`, `src/Api/Dtos/CreateOrganisationConflictResponse.cs`, `src/Api/Mapping/SubsidiaryExtensions.cs`, `src/Api/Endpoints/Organisations/Subsidiaries/Post.cs`, `src/Api/Endpoints/Organisations/Post.cs` | 3 | The `409` bodies of both v2 `POST` endpoints as types (Decisions, "Typed `409` bodies"), the item of the subsidiaries `409` body, the mapping of `SubsidiaryConflicts` to those items, and the handler arm that returns the problem details (Decisions, "`409` in code") |
| `src/Api/Endpoints/Endpoints.cs`, `src/Api/Program.cs` | 2 | `MapSubsidiariesPost()`; the service and the route constraint registered |
| `README.md` | 1, 2, 3 | "Postgres schema changes" names changelog 1.6, and the sentence that lists the tables the integration tests empty names `subsidiary` (slice 1); the "API v2" paragraph names the endpoint and this spec (slice 2), and the rules for a subsidiary that is already linked and the `409` (slice 3) |

No v1 endpoint, DTO, service or Mongo index changes. No NuGet package is added. A comment that records one of these decisions points at "spec 0010, Decisions".

### OpenAPI

`/openapi/v2.json` gains `POST /organisations/{id}/subsidiaries/{service}`: the two path parameters, the request and `201` schemas, the `400` and `404` responses, and the `Accept` header and `406` that `AcceptHeaderOperationTransformer` adds. Slice 3 adds the `409`, with a schema that names its `subsidiaries` and their `reason` values, and gives the `409` of the v2 `POST /organisations` a schema that names its `organisationId` (Decisions, "Typed `409` bodies"). `OpenApiTests.OpenApiV2_VerifyAsExpected` is re-verified in slices 2 and 3 after its diff is read. `/openapi/v1.json` does not change.

### Tests

`*.verified.*` snapshots are frozen artefacts. The only existing snapshot that changes on purpose is `OpenApiTests.OpenApiV2_VerifyAsExpected`, in slices 2 and 3. Test data is synthetic. Integration tests create their own organisations through the v2 `POST /organisations`, with Companies House numbers from `CompaniesHouseNumbers.Generate` or a type that has none.

| Project | Slice | Test |
|---|---|---|
| `Api.Tests` (`Data/PostgresDbContextModelTests.cs`) | 1 | The table, its columns with `valid_from` and `valid_to` as dates, and the unique filtered index |
| `Api.Tests` (new `Data/WasteServiceCodesTests.cs`) | 1 | `WasteServiceCodes.All` holds `rpd` and nothing else |
| `Api.IntegrationTests` (`Scenarios/DatabaseChangelogTests.cs`) | 1 | The `v1.6.0` tag |
| `Api.IntegrationTests` (new `Scenarios/SubsidiarySchemaTests.cs`) | 1 | A link is stored and read back through `PostgresDbContext` with `created_at` and `updated_at` set and `valid_from` as given, not the time of the save. A second current link for the same child and service is rejected by `ux_subsidiary_current`, and accepted once the first has a `valid_to`. A row whose parent is its child is rejected. A row whose `valid_to` is before its `valid_from` is rejected, and one whose `valid_to` is its `valid_from` is accepted. `ck_subsidiary_service` accepts every code in `WasteServiceCodes.All` and rejects `dwt`. An organisation with a link cannot be deleted. The fixture's `TRUNCATE` clears the table |
| `Api.Tests` (new `Dtos/AddSubsidiariesRequestValidatorTests.cs`) | 2 | Each body rule with its JSON path key; several failures report every key; a GUID in upper case and without hyphens is accepted |
| `Api.Tests` (`Data/WasteServiceCodesTests.cs`, new `Endpoints/Organisations/Subsidiaries/WasteServiceRouteConstraintTests.cs`) | 2 | `Find` gives `rpd` for `rpd` and `RPD`, and null for `dwt`, an empty value and null. The constraint matches `rpd` and `RPD`, and does not match `dwt` or a route without the value. `CreateOrganisationRequestValidatorTests` passes with no change |
| `Api.Tests` (new `Endpoints/Organisations/Subsidiaries/PostTests.cs`, with a substitute `ISubsidiaryService`) | 2 | `SubsidiariesAdded`: `201`, no `Location`, a Verify snapshot of the body in request order with each `status`. `ParentOrganisationNotFound`: `404`, empty. `SubsidiaryOrganisationsNotFound`: `400` with the item keys. An invalid body: `400` and the service is not called. No credentials: `401`. A read-only client: `403`. No version and `version=1`: `404`. `version=3`: `406`. `dwt` and an id that is not a GUID: `404`, with and without credentials. `RPD`: the service is called with `rpd` |
| `Api.Tests` (new `Services/SubsidiaryServiceTests.cs`, `Mapping/SubsidiaryExtensionsTests.cs`) | 2 | A missing parent and a missing subsidiary save nothing. Each new link gives one `subsidiary` row with the values of "Persistence". The response mapping keeps request order, omits a null `externalSubsidiaryId`, includes one that is set, and gives each outcome its `status` |
| `Api.Tests` (`Endpoints/OpenApi/OpenApiTests.cs`) | 2, 3 | v2 snapshot re-verified; v1 snapshot unchanged |
| `Api.IntegrationTests` (new `Scenarios/AddSubsidiariesTests.cs`) | 2 | Jira Scenario 1 end to end: a parent and two subsidiaries are created, then added: `201`, the body with `status` `CREATED` for both, and two `subsidiary` rows with the parent, the child, `service` `rpd`, `valid_from` the sent joiner date, and `valid_to` and `external_subsidiary_id` null. `RPD` in the path is stored as `rpd`. An unknown parent: `404`, no row. One unknown subsidiary among valid ones: `400` under its key and no row for any item. The validation cases, `401`, `403`, `404` without `version=2`, `406`, and `404` for `dwt`, each with no row added |
| `Api.Tests` (`Services/SubsidiaryServiceTests.cs`, `PostTests.cs`) | 3 | Same parent with the same date: `Unchanged`, nothing saved. Same parent with a later date: `Updated`, the current row gets the date as its `valid_to`, and a new row has it as its `valid_from` and keeps the `external_subsidiary_id`. Same parent with an earlier date: `Updated`, the current row gets its own `valid_from` as its `valid_to`, and a new row has the earlier date as its `valid_from`. Another parent: `HAS_ANOTHER_PARENT` with that parent. A circle of two and of three organisations: `CIRCULAR_RELATIONSHIP`. Conflicts sent with new, unchanged and updated items: every conflict reported, nothing saved or changed. A violation of `ux_subsidiary_current` is evaluated again once and gives the result of the committed rows, and a second one is thrown. `SubsidiaryConflicts` gives the `409` body, and the three outcomes give their `status` |
| `Api.IntegrationTests` (new `Scenarios/AddSubsidiariesExistingLinkTests.cs`) | 3 | Jira Scenarios 4 to 6, 9 and 10. The same request twice: `201` both times, the second with every item `UNCHANGED`, no row is added, and no `valid_from`, `valid_to` or `updated_at` changes. The same link with a later date: `201` with `UPDATED`, the row stored before has that date as its `valid_to`, a new row has it as its `valid_from`, and the subsidiary has one current row. The same link with an earlier date: `201` with `UPDATED`, the row stored before has its own `valid_from` as its `valid_to`, a new row has the earlier date as its `valid_from`, and the subsidiary has one current row. A new subsidiary, an unchanged one and one with another date in one request: `201` with `CREATED`, `UNCHANGED` and `UPDATED`. A date change sent with a subsidiary that has another parent: `409` naming that one only, and no row is added or changed. A link ended through `PostgresDbContext`: its subsidiary is added to another parent with `201`. A added under B, then B under A: `409`. Ten identical concurrent requests: every one `201`, and one link. Two concurrent requests that add one subsidiary to two parents: one `201`, one `409` |
| `Api.V1.Tests` | all | No test or snapshot changes; every test passes as it is |

### Work breakdown

Three pull requests: the constraints keep a schema change apart from behaviour, and the endpoint with its rules would exceed the size guide as one (author, 27 November 2026). Estimates in non-generated changed lines: about 300, 750 and 600.

| Slice | Work | Verified by |
|---|---|---|
| 1 | Schema. "Schema: Liquibase changelog": `db.changelog-1.6.xml` and its include, the entity, `PostgresDbContext`, `WasteServiceCodes`, `subsidiary` in the `TRUNCATE` of `PostgresTestDataFixture` and in the two sentences that list the tables it empties (Decisions, "Test data clearing"), the model, service list, changelog and schema tests, and the README paragraph for 1.6. Stops there: no DTO, service, endpoint or OpenAPI change | `Api.Tests`; `Api.IntegrationTests` against Compose, where Liquibase applies `v1.6.0`; `Api.V1.Tests`. Criterion 11, and criterion 12 for this slice |
| 2 | New links. "The request", "The response", and "Outcomes and errors" down to the row for a subsidiary with no current link; "Persistence" without the rules for existing links: the DTOs, validator and filter, the route constraint, `Post.cs`, the mapping, `ISubsidiaryService` with `SubsidiariesAdded`, `ParentOrganisationNotFound` and `SubsidiaryOrganisationsNotFound`, the OpenAPI snapshot and the README paragraph. Stops there: every `status` is `CREATED`, a subsidiary that already has a current link fails on `ux_subsidiary_current` and gets `500`, and circles are not checked, until slice 3 | `Api.Tests`, `Api.IntegrationTests` and `Api.V1.Tests`; the v1 OpenAPI snapshot passes with no diff. Criteria 1 to 6, and criterion 12 for this slice |
| 3 | Existing links. The three outcome rows for a subsidiary that already has a current link, the rule for the same and for another joiner date, the `409` body, the circle check, and "One transaction, ended rows first" and "Concurrency": the `Unchanged` and `Updated` outcomes, `SubsidiaryConflicts`, the service and handler changes, the `409` in the OpenAPI snapshot and the README | `Api.Tests`, `Api.IntegrationTests` and `Api.V1.Tests`. Criteria 7 to 10, and criterion 12 for this slice |

## Acceptance Criteria

- [ ] 1. A v2 `POST /organisations/{id}/subsidiaries/rpd` with the `write` scope, a stored parent and stored subsidiary organisations that have no current link returns `201`, and stores one `subsidiary` row (parent, child, `rpd`, `valid_from` the `joinerDate`, no `valid_to`) for each item (Jira Scenario 1).
- [ ] 2. The `201` body holds one item for each request item, in request order, with `organisationId`, the `joinerDate` of its current link and a `status` of `CREATED`, `UNCHANGED` or `UPDATED`; `externalSubsidiaryId` is absent when the link has no `external_subsidiary_id`; there is no `Location` header; `RPD` in the path is accepted and stored as `rpd`.
- [ ] 3. A body with `subsidiaries` missing or empty, an `organisationId` that is missing, not a GUID, repeated or equal to the path `id`, or a `joinerDate` that is missing or not a `YYYY-MM-DD` date returns `400` with every failing field keyed by its JSON path, and stores nothing (Jira Scenarios 2 and 3).
- [ ] 4. An `organisationId` that no organisation has returns `400` keyed by that item's JSON path, and no item of the request is stored.
- [ ] 5. A parent `id` that no organisation has returns `404` with an empty body; an `id` that is not a GUID and a `service` other than `rpd` return `404` with an empty body, with or without credentials (Jira Scenario 7).
- [ ] 6. No or invalid credentials return `401` and credentials without the `write` scope `403`, both with an empty body (Jira Scenario 8); a version above 2 returns `406`; a request without `version=2` returns `404`.
- [ ] 7. Adding a subsidiary that already has a current link to the same parent returns `201`: with the same `joinerDate` its `status` is `UNCHANGED` and no row is added or changed; with another `joinerDate` its `status` is `UPDATED`, the existing row is ended, with that date as its `valid_to` when it is later and with its own `valid_from` when it is earlier, a new row has that date as its `valid_from`, and the subsidiary has one current link (Jira Scenarios 4 to 6).
- [ ] 8. Adding a subsidiary that has a current link to another parent in the service returns `409` with `reason` `HAS_ANOTHER_PARENT` and that parent's id, and stores or changes no item of the request; a link that has a `valid_to` does not count (Jira Scenario 9).
- [ ] 9. Adding a subsidiary that is an ancestor of the parent in the service returns `409` with `reason` `CIRCULAR_RELATIONSHIP`, for a circle of two and of more organisations, and stores or changes nothing (Jira Scenario 10).
- [ ] 10. Concurrent identical requests store one link, and every one returns `201`; two concurrent requests that add one subsidiary to two parents store one link, and one returns `201` and the other `409`.
- [ ] 11. Changelog `db.changelog-1.6.xml` adds `subsidiary` with the columns, foreign keys, checks and unique index of "Schema: Liquibase changelog", and tags `v1.6.0`; `organisation_lifecycle` is not created; the database rejects a second current link for a subsidiary in a service, a link from an organisation to itself, a `valid_to` before the `valid_from` and a service other than `rpd`; changelogs 1.0 to 1.5 are unchanged and no EF Core migration exists.
- [ ] 12. `/openapi/v2.json` describes the endpoint with its `201`, `400`, `404`, `406` and, from slice 3, `409` responses; `/openapi/v1.json` is unchanged; `Api.V1.Tests` passes with no test or snapshot changed; after every slice the full gate passes and no NuGet package is added.

## Out of Scope

- Creating the subsidiary organisation in this call: it is created with `POST /organisations`.
- Generating or accepting an external subsidiary id (Decisions, "External subsidiary id"), and loading the ids the Azure account service holds.
- Removing a subsidiary from its parent (`DELETE` with `leaverDate`): the Confluence page describes it, and it is MAV-23, in the backlog. This story ends a record only to replace it with one for the same parent.
- Reading subsidiaries (MAV-19, MAV-20), and showing them on `GET /organisations/{id}`.
- Joiner and leaver codes, the W&CE change code list and change reasons: the model has no column for them since `organisation_lifecycle` was removed (Decisions, "One table").
- A state on the link (pending, approved, redacted) and approval of a link (Decisions, "No state on the link").
- An outbox event for the write (ADR-016): the repo has no outbox yet.
- An obligation year on the link.
- Services other than `rpd`.
- Checking that either organisation is validated in Defra ID (ADR-003): the API has no Defra ID link in this phase. Both must exist in the store.
- A `Location` header, and a message body on `401`, `403` or `404`.
- The file upload of the prototype, and any Companies House look-up.
- A response-time target: the story's NFR section names none.

## Decisions

| Topic | Decision |
|---|---|
| Stored here | The Organisations API owns the organisations and the relationships between them (Darren Walker, Slack, relayed 27 November 2026; ADR-003, Agreed). The Confluence question "should we even store the relationships" is answered by that |
| A subsidiary is an organisation | "A child organisation, with its own public ID" (ADR-159); the prototype creates it from a Companies House number, a name, an address and a nation, which is the v2 `POST /organisations`. So the request carries the `organisationId` of the Confluence contract, and Jira Scenarios 2 and 3 are about `organisationId` and `joinerDate` only |
| Per service | Relationships are identified per service (Darren Walker, Slack, relayed 27 November 2026), which is why the path has `<service>`. The link stores the service, and ADR-003's "an org has at most one parent" is applied as one current parent per service |
| Add, not replace | The call adds links; the Confluence page ends them with a separate `DELETE`. The story's "store what subsidiaries are currently associated" is not read as replacing the list |
| One table | `subsidiary` only, with the joiner date in its `valid_from`: the schema update the author relayed on 30 November 2026, which the Miro board shows. `organisation_lifecycle` is removed from the model and is not created. This replaces the first draft of this spec, which followed the board of 27 November 2026 and kept the joiner date on a lifecycle row. It brings into scope a table spec 0003 left out; spec 0003 is not edited |
| Beyond the board | The board shows columns and keys only. `ck_subsidiary_service`, `ck_subsidiary_not_self`, `ck_subsidiary_valid_to`, the two indexes on the organisation columns and `ux_subsidiary_current` are added for the rules above |
| Column names | The board's names in snake_case: `parent_organisation_id`, `child_organisation_id` and `external_subsidiary_id` (before 30 November 2026 the board had `SubsidiaryId`, `OrganisationId` and `PublicSubsidiaryId`, and no child or service column). The API keeps the names of the Confluence contract: `organisationId` for the child, and `externalSubsidiaryId`, which the contract had as `rpdExternalSubsidiaryId` until 30 November 2026 |
| Dates on the link | `valid_from` and `valid_to` are `date` columns, as on the board; the tables of spec 0003 have `timestamptz`. `valid_from` is the joiner date the caller sends and not the time the row was stored, so `TimestampInterceptor` does not set it and the entity is not `IValidFrom`. It is not null: every row this story writes has a joiner date (Decisions, "`joinerDate`"). `valid_to` is set by this story only when a new joiner date replaces the row: to that date when it is later, and to the row's own `valid_from` when it is earlier (Decisions, "A link that already exists"). `ck_subsidiary_valid_to` therefore accepts a `valid_to` equal to the `valid_from`, where the checks of spec 0003 need it to be later. An assumption for MAV-23, the story that removes a subsidiary, to confirm: `valid_to` then holds the leaver date |
| `joinerDate` | A date only, as the Confluence example `2026-09-01` shows (author, 27 November 2026), stored as `valid_from` (author, 30 November 2026). No obligation year: joiner and leaver dates are what is stored (Darren Walker, Slack, relayed 27 November 2026). Required (author, 30 November 2026): it fits a caller that processes a registration submission. Today's add of a single subsidiary asks for no joiner date (UCD board), so a journey without one needs a change to the request and to `valid_from` |
| Version | A new v2-only endpoint. The story's "as this endpoint already exists all solutions built will need to be versioned" does not apply: no v1 endpoint has this path |
| Service list | `WasteServiceCodes.All` and a check constraint, the pattern of `OrganisationTypeCodes`, not configuration: one value today. The list has a unit test of its own in `Api.Tests` from slice 1, as `OrganisationTypeCodes.All` has: coverage counts `Api.Tests` only, and no other unit test reads the list until slice 2 (planning of slice 1, 30 November 2026) |
| Unknown service | `404` from routing through a route constraint, the same answer as an id that is not a GUID (spec 0006), so the path is checked before the body |
| Error bodies | `401`, `403` and `404` are empty, as specs 0005 and 0006 decided for v2. Jira Scenarios 7 and 8 asked for a message until 30 November 2026 and now ask for an empty body |
| Unknown subsidiary | `400` under the item's key, not `404`: the resource of the path exists and the fault is in the body |
| Check order | Routing, authentication, authorisation, version and body checks, then validation, then the parent, then the subsidiaries, then existing links, as spec 0008 orders its checks |
| All or nothing | One transaction for the request. A request with an item that fails validation or cannot be added stores and changes nothing: the caller corrects or drops the items the response names and sends the rest again. A subsidiary that is already linked to the parent is not such an item |
| Status and `Location` | `201` for every success (author, 30 November 2026), also when every item was already linked with the same joiner date and nothing was stored: one success code, and each item's `status` says what happened. No `Location`: the call creates no single resource, and the read of subsidiaries is MAV-19 |
| Batch size | No upper limit on the number of items (author, 30 November 2026): no source gives one for this endpoint. Earlier drafts of this spec assumed 100, the size ADR-011 gives for a bulk call |
| A link that already exists | Not an error (author, 30 November 2026): one `409` for the whole request does not fit a request in which some subsidiaries are new and others are already linked. The same joiner date changes nothing. Another joiner date ends the current record and stores a new record, so the record stored before is kept: the UCD board records the regulators' need for an audit trail of joiners and leavers for each compliance year. A later date is the `valid_to` of the ended record. An earlier date is not: the record is ended on its own `valid_from` (author, 30 November 2026, later that day), so that no record ends before it starts. This replaces two earlier answers of this spec: the first draft, which returned `201` and updated the date in place, and the `409` with `ALREADY_A_SUBSIDIARY` of earlier on 30 November 2026, which followed the duplicate rule of spec 0008. Jira Scenario 4 was rewritten to match on 30 November 2026, as Scenarios 4 to 6: the same, a later and an earlier joiner date |
| Item `status` | Each item of the `201` has a `status` of `CREATED`, `UNCHANGED` or `UPDATED`, so that one success code can cover the three outcomes and a caller can see that a record was replaced. The member was added to the Confluence contract on 30 November 2026 |
| Response items | Each item has `organisationId`, `joinerDate` and `status`, and `externalSubsidiaryId` when its link has one, the members of the Confluence contract since 30 November 2026. `joinerDate` is returned for each item (author, 30 November 2026) |
| `409` body | One problem details body that lists every item that cannot be added with a `reason`, `HAS_ANOTHER_PARENT` or `CIRCULAR_RELATIONSHIP`, and the current parent for `HAS_ANOTHER_PARENT`, since the caller needs it to end that link. As in spec 0008 it names ids and repeats no stored details. Unlike spec 0008 it has no `Location` header: a request can hold many subsidiaries, and no endpoint reads a link until MAV-19 |
| Circle check | Walking up from the parent through current links, in the service. Two concurrent requests that link A under B and B under A can both pass it (Risks) |
| Separate service | `ISubsidiaryService`, not more methods on `IPostgresOrganisationService`: one responsibility per class. It needs no "Postgres" in its name, as no Mongo service has the name |
| External subsidiary id | This story generates and accepts none (author, 30 November 2026: "ignore it for now, we are going to generate it"): `external_subsidiary_id` stays null, and the response gives `externalSubsidiaryId` once something sets it. This service is to generate the id, and the story that does so settles what the first draft asked: in RPD today the producer gets the id before the registration file that carries the joiner date, the data model says six digits and the bulk example ten, and the Azure account service still issues these ids |
| Joiner code | None (author, 30 November 2026): there is no code now, and one can be added later. Submissions come with a joiner or leaver code (Darren Walker, Slack), the Confluence request has none, and ADR-011 says RPD codes are not the API's vocabulary. The model has no column for one since the schema update of 30 November 2026, so adding one is a changeset |
| Another parent | A subsidiary with a current link to another parent in the service gets `409`, and the caller removes it from the old parent first (author, 30 November 2026). No endpoint does that until MAV-23 (Risks) |
| No state on the link | None in this story (author, 30 November 2026): a link is current from the moment it is stored, and a later story adds a state if one is needed. ADR-003 gives a relationship a state, and until 30 November 2026 the story said "persist with the correct state". The UCD board lists "is there any kind of approval process?" among its own open questions, and records that regulators accept or reject a group through the registration file only |
| Jira wording | The story was updated on 30 November 2026 and needs no further change (author, that day): Scenario 1 got a "Given", stores a record with the `joinerDate` as its `ValidFrom` where it said "the correct state", gives the `status` `CREATED` and lost its link placeholder; Scenario 4 became Scenarios 4 to 6; Scenario 7 covers an unknown organisation and an unknown service; Scenario 8 uses `POST` and the right path; both ask for an empty body; and Scenarios 9 and 10 describe the `409` |
| Answers of 30 November 2026 | The first draft was written on a working answer for five open questions (author, 27 November 2026). The author answered them on 30 November 2026, each as the working answer: "External subsidiary id", "`joinerDate`", "Joiner code", "Another parent" and "No state on the link" |
| Test data clearing | `subsidiary` references `organisation`, and the `TRUNCATE` of `PostgresTestDataFixture` (spec 0009, delivered) has no `CASCADE`, so it fails until it names the table: slice 1 adds it. This adds to "What to clear" of spec 0009, which is not edited. Spec 0009 also wrote the list of emptied tables into two sentences, in the README ("Running integration tests with dependencies") and in `doc/constraints.md` ("Tests"); slice 1 adds `subsidiary` to both, so that neither describes a `TRUNCATE` that has changed (planning of slice 1, 30 November 2026) |
| Shared validation walk | `AddSubsidiariesRequestValidator` needs the walk that `CreateOrganisationRequestValidator` holds: the data annotations of every member and the `IValidatableObject` rules of every node, each error keyed by its JSON path. Slice 2 moves that walk to an internal `JsonPathValidator` which both validators call. A copy would be duplicated new code, which the Sonar gate limits to 3%. No rule, key or message of the v2 create changes, and `CreateOrganisationRequestValidatorTests` is not edited (planning of slice 2, 1 December 2026) |
| Service code of the path | `WasteServiceCodes.Find` gives the stored code for a value of the path, without regard to case, or null. `WasteServiceRouteConstraint` matches when it gives a code, and the handler passes that code to `ISubsidiaryService`, so one rule decides what the route accepts and what is stored (planning of slice 2, 1 December 2026) |
| `409` in code | `SubsidiaryConflict` holds `OrganisationId`, a `Reason` of the enum `SubsidiaryConflictReason` (`HasAnotherParent`, `CircularRelationship`) and a nullable `ParentOrganisationId`. The enum carries its wire values, `HAS_ANOTHER_PARENT` and `CIRCULAR_RELATIONSHIP`, as `RegistrationStatus` does. `SubsidiaryExtensions` maps each conflict to a `SubsidiaryConflictResponse`, which omits a null `parentOrganisationId`, and the handler returns them in the `subsidiaries` member of an `AddSubsidiariesConflictResponse` (Decisions, "Typed `409` bodies"). The endpoint description gains one sentence for the `409`, so the v2 OpenAPI snapshot changes in the description, the `409` response and its schemas, the two new `status` values and the create's `409` schema, and nowhere else. The snapshot of the `201` body from slice 2 is not changed: the new outcomes have tests of their own (planning of slice 3, 2 December 2026) |
| Two saves, and a retry by the execution strategy | The work the execution strategy runs starts from an empty change tracker, attaches each row to end, marks its `valid_to` as modified, saves, adds the new rows and saves again. A transient failure makes the strategy run it again after the transaction is rolled back, and each run then sends both saves in full. The method that opens the transaction is a `protected virtual` seam, as the look-ups of the service are: the unit tests replace it and prove the two saves and their order, and `Api.IntegrationTests` proves the transaction (planning of slice 3, 2 December 2026) |
| Evaluated again | After a failure on `ux_subsidiary_current` the service evaluates every item again from the look-up of current links. The parent and the organisations of the request are not read again: no endpoint deletes an organisation. No log entry is written for it, so a request still logs one entry. The success entry gives the number of items of the request, and the `409` entry the number of items that cannot be added (planning of slice 3, 2 December 2026) |
| Circle walk | The ancestors of the parent are read once for each evaluation, and only when an item has no current link: an item that is already linked needs no circle check. The walk stops at an organisation it has already seen, so a circle that concurrent requests stored (Risks) cannot hold a later request (planning of slice 3, 2 December 2026) |
| Shared test helpers | `AddSubsidiariesExistingLinkTests` needs the helpers `AddSubsidiariesTests` holds: the request, its body and the stored links. Slice 3 moves them to an abstract `AddSubsidiariesTestBase` that both classes derive from. No test of slice 2 changes (planning of slice 3, 2 December 2026) |
| Typed `409` bodies | Both v2 `409` bodies are types derived from `ProblemDetails`: `AddSubsidiariesConflictResponse` with `subsidiaries`, and `CreateOrganisationConflictResponse` with `organisationId`. Each endpoint declares its type for the `409`, and its handler returns an instance of it through `TypedResults.Problem`, so the document and the body come from one type. A plain `ProblemDetails` schema left `subsidiaries[].reason`, `subsidiaries[].parentOrganisationId` and the create's `organisationId` out of `/openapi/v2.json`, and a client generated from it had no typed access to them. `reason` lists its two values. The bodies themselves do not change: the snapshot of the add `409` body passes with no diff, and the field assertions on the create's `409` body in `PostTests` and `DuplicateOrganisationTests` pass unchanged. The `409` of the v2 create belongs to spec 0008, which is delivered and not edited: this adds its schema only (review of slice 3, 3 December 2026) |
| Outbox | No event is written: the repo has no outbox. The story that adds it covers this endpoint |

## Open Questions

None. The five questions of the earlier drafts were answered by the author on 30 November 2026 (Decisions, "Answers of 30 November 2026"), and the story wording is updated (Decisions, "Jira wording").

## Dependencies

- MAV-11 (spec 0005), MAV-12 (spec 0006), MAV-42 (spec 0007) and MAV-17 (specs 0008 and 0009), all merged: the v2 create the tests use to store organisations, changelog 1.5, which 1.6 follows, and the test data fixture that slice 1 extends (Decisions, "Test data clearing").
- The slices deploy in order, and slice 3 should follow slice 2 closely (Risks).
- MAV-19 and MAV-20 read this table. MAV-23 removes a subsidiary from its parent and is in the backlog; a subsidiary cannot change parent until it is delivered (Risks).

## Risks

| Risk | Level | Mitigation |
|---|---|---|
| An answer of 30 November 2026 is changed at the review of this spec or after development starts | Low | The spec is reviewed before slice 1 starts; no service consumes v2 yet |
| Between slices 2 and 3 a repeat add gets `500` and a circle can be stored | Low | No service consumes v2 yet; slice 3 follows directly; the pull request of slice 2 says so in "How to test" |
| Two concurrent requests link A under B and B under A, and both pass the circle check | Low | Links are written by one consumer processing submissions; the database cannot express the rule; a later story can serialise subsidiary writes per service if it is seen |
| A subsidiary that moves to another group cannot be added to its new parent: the old link gives `409` and no endpoint removes a subsidiary from its parent. The UCD board shows the same block in RPD today, where a subsidiary stays linked after its leaver code is sent, the group it joined cannot take it on, and the helpdesk has to step in | Medium | MAV-23, which removes a subsidiary (the Confluence `DELETE` with `leaverDate`), is delivered before a service consumes this endpoint; until then a link is ended in the database only; the `409` names the current parent |
| A caller sends a wrong joiner date for a subsidiary that is already linked: the current record is ended and a new one stored, and sending the right date again adds a third | Low | No record is overwritten, so the history shows each change; the item's `status` `UPDATED` tells the caller that a record was replaced; no service consumes v2 yet |
| An ended record means "replaced by a new joiner date" in this story and may mean "left the group" once a subsidiary can be removed, and the row alone does not say which | Low | A replaced record is followed by a record for the same parent whose `valid_from` is its `valid_to`, or has the same date in `valid_from` and `valid_to`; MAV-23 decides whether that is enough |
| The decision to store relationships here is revisited: handling them per service is called "a bit of a red flag" in the same Slack thread, the UCD board suggests leaving the yearly relationship to the registration file, and it records earlier research in which users did not see their legal entities as parent and child | Medium | The service is on the row, so the data can be handed to a service; the table is used by this endpoint only until MAV-19 |
| `valid_from` on `subsidiary` is a date the caller sends, where the tables of spec 0003 hold the time the service stored the row: a later story treats the two alike, or reads a joiner date in the future as "not yet current" | Low | Decisions, "Dates on the link"; the entity is not `IValidFrom`; a link is current by `valid_to` alone, and "Outcomes and errors" says so |
| With `organisation_lifecycle` removed the model has no place for a leaver code or a change reason, which registration submissions carry (Decisions, "Joiner code") | Low | Out of scope here; MAV-23 adds what it needs with a changeset, while the table has little data |
| A request has no item limit, so a very large one is one long transaction and one large response | Low | Links are written by one consumer processing submissions; a limit can be added later without a schema change |
| The IDs the Azure account service issues clash with IDs issued here | Low | None is issued by this story; the story that generates them settles how they relate to the ids of the Azure account service (Decisions, "External subsidiary id") |

## Notes

- Branches: `MAV-18-add-subsidiaries-to-organisation-spec` for this spec, then `MAV-18-add-subsidiaries-to-organisation-slice-1` to `-slice-3`.
- The Jira comment on the story ("Is a subsidiary an organisation in its own right?") is answered by Decisions, "A subsidiary is an organisation".
- The architecture site, the prototype and the UCD board are named by title and not linked: this repository is public.
- The UCD board was read after the first draft of this spec. It changed no working answer: it added evidence to the questions that are now Decisions, "External subsidiary id", "`joinerDate`" and "No state on the link", to one other entry of Decisions and to two entries of Risks. Its design suggestions are marked on the board as suggestions, not decisions.
- On 30 November 2026 the result for a subsidiary already linked to the same parent changed twice: first to a `409`, then to the `201` of Decisions, "A link that already exists", with its rule for the same and for another joiner date. Later that day the rule for an earlier joiner date was added: its first form ended the record on the date sent, which for an earlier date is before the record's `valid_from`. The spec was not yet delivered, so it was edited in place.
- On 30 November 2026 the schema also changed from two tables to one (Decisions, "One table", "Column names" and "Dates on the link"), and the spec was edited in place again. The frame "Waste Organisation service" of the Miro board is the source; other parts of the board still showed `ORGANISATION_LIFECYCLE` that day.
- On 30 November 2026 the Confluence contract changed too (versions 42 and 43): `rpdExternalSubsidiaryId` became `externalSubsidiaryId`, and `status` and `joinerDate` were added to the response. The spec follows it. The page's "Questions" still ask what happens when a link exists with another joiner date; Decisions, "A link that already exists", answers that.
- The pull request of slice 1 says in "How to test" that changelog 1.6 must be applied.
- Ids and dates in the examples are synthetic.
