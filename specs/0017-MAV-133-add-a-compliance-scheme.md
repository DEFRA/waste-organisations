# MAV-133: Add a compliance scheme

| | |
|---|---|
| Type | Feature: a new v2 endpoint, `POST /compliance-schemes`, stores a compliance scheme with its name, operator, service and regulator nation in a new Postgres table, `compliance_scheme`, and refuses a scheme that is already stored with `409`. Two existing things change: `subsidiary.service` holds the service code in upper case, and the v2 `POST /organisations` accepts `regulatorNation` in any case. No v1 behaviour changes |
| Priority | P1 (High): MAV-68 (retrieve a scheme) and MAV-70 (add members) are both blocked by this story, which supplies their test data. Confirmed by the author on 23 December 2026 |
| Parent | MAV-10 Access to org data via Org API |
| Risk | Medium: slice 1 changes stored data that released endpoints read (see Risks) |
| Source | Jira story MAV-133 as read on 23 December 2026 after its last update of that day (context, Scenarios 1 to 6, out of scope, answered open questions), and its comment of 22 December 2026 with the seven compliance scheme rules; the review call of 23 December 2026; Confluence "Organisations API - waste-organisations", version 53, "Add Compliance Scheme"; Confluence "Standardised v2 scenarios", version 1; the Manage Account Miro board, table `ComplianceScheme`, as read on 23 December 2026; the author's answers of 23 December 2026, recorded in Decisions; specs 0005, 0008, 0010, 0011 and 0014 (delivered) |

## Problem/Opportunity

The W&CE Organisation Service is to be the source of truth for compliance schemes and their members. Today it stores none: RPD services cannot create, read or add members to a scheme through it, and the stories that read a scheme (MAV-68) and add members (MAV-70) have no data to work on until the existing schemes are migrated.

This story adds the create. With it a scheme can be stored through the API, so MAV-68 and MAV-70 can be built and tested before any migration.

The rules, from the story and its comment of 22 December 2026:

- A scheme has a name, an operator, a service and a regulator nation. The operator is an organisation that this service already stores.
- An operator can run schemes for several services, more than one scheme for one service, and a separate scheme for each nation.
- A scheme is identified by its operator, service, name and nation. No two schemes have the same four values.

What is already in place:

- **No scheme code or table.** Spec 0003 left `compliance_scheme` and the other scheme tables out of scope. `changelog/` ends at `db.changelog-1.7.xml`, tag `v1.7.0`.
- **The v2 create of an organisation** (`src/Api/Endpoints/Organisations/Post.cs`, specs 0005 and 0008): a body wrapped in an envelope, `CreateOrganisationValidationFilter` with `CreateOrganisationRequestValidator` and `JsonPathValidator` for the `400`, a closed set of result records (`CreateOrganisationResult`), the typed `409` body `CreateOrganisationConflictResponse` with a `Location` header, and `ILondonClock.Today` as `valid_from`.
- **"No organisation has this id."** (`SubsidiaryExtensions.ToNotFoundErrors`, spec 0010): an id that no organisation has is a `400` under the JSON path of the member that carries it.
- **Service codes:** `WasteServiceCodes.All` holds `rpd` only, in lower case, and so do `ck_subsidiary_service` and every stored `subsidiary.service`. The subsidiaries endpoints take the service in the path, in any case, and no response of theirs holds it.
- **Nation codes:** the `RegulatorNation` enum and `[JsonEnumValue<RegulatorNation>]` on `OrganisationRequest.RegulatorNation`; `ck_organisation_regulator_nation` in the schema. The attribute matches the exact case today, so `gb-eng` is a `400` on `POST /organisations`.
- **Dates:** validity columns are `date` since spec 0014; `created_at` and `updated_at` come from `TimestampInterceptor`.
- **Test data clearing:** `PostgresTestDataFixture.ClearAsync` truncates `subsidiary`, `organisation_address`, `organisation` and `address` without `CASCADE`, so a new table that references `organisation` has to join the list.

Who benefits: RPD services and Manage Account, which get schemes in the source of truth; the team, which can build and test MAV-68 and MAV-70 without a migration.

## Proposed Solution

### The request

`POST /compliance-schemes`, version 2 only, `write` scope. The body follows the Confluence contract:

```json
{
  "complianceScheme": {
    "name": "Packaging Compliance Scheme",
    "operatorOrganisationId": "0199c0f5-9d8c-7b6a-8e4d-3c2b1a0f9e8d",
    "service": "RPD",
    "regulatorNation": "GB-ENG"
  }
}
```

Every member is required. Each is bound as a string and trimmed before it is checked and stored, so a wrong value is a validation error under its JSON path and not an unreadable body. The one exception is the length of `name`, which counts the value as sent, before it is trimmed (Decisions, "Design and tests of slice 4").

| Member | Rule | Message when broken |
|---|---|---|
| `complianceScheme` | Required | "The complianceScheme field is required." |
| `name` | Required and not blank; at most 100 characters; no null character, U+0000 | "The name field is required.", also for a blank value, as `[Required]` reports it; "The name field must be at most 100 characters."; "The name field must not contain a null character." |
| `operatorOrganisationId` | Required; a GUID | "The operatorOrganisationId field is required."; "The operatorOrganisationId field must be a GUID." |
| `service` | Required; a code in `WasteServiceCodes.All`, today `RPD`, compared without regard to case: `rpd` and `Rpd` are accepted | "The service field is required."; "The service field must be one of RPD." |
| `regulatorNation` | Required; `GB-ENG`, `GB-SCT`, `GB-WLS` or `GB-NIR`, compared without regard to case: `gb-eng` is accepted | "The regulatorNation field is required."; "The regulatorNation field must be one of GB-ENG, GB-SCT, GB-WLS, GB-NIR." |

Errors are keyed by JSON path, for example `complianceScheme.service`, and every failing member is reported.

### The response

A new scheme gives `201 Created` with `Location: /compliance-schemes/{id}` and the stored scheme in the same envelope:

```json
{
  "complianceScheme": {
    "id": "0199c0f6-2a3b-7d4e-8f5a-6c7d8e9f0a1b",
    "name": "Packaging Compliance Scheme",
    "operatorOrganisationId": "0199c0f5-9d8c-7b6a-8e4d-3c2b1a0f9e8d",
    "service": "RPD",
    "regulatorNation": "GB-ENG"
  }
}
```

The item has these five members and no other: no state, no members list, and none of `validFrom`, `validTo`, `createdAt` and `updatedAt`, which are stored and not returned (Decisions, "Response members"). `name` is returned as stored, trimmed. `service` is returned as stored, in upper case: `RPD`, whatever case the request used (Decisions, "Service as stored"). `regulatorNation` is returned as stored, in upper case: `GB-ENG` (Decisions, "Nation matching").

The `Location` path answers `404` until MAV-68 adds `GET /compliance-schemes/{id}` (Decisions, "`Location` header").

### Outcomes and errors

Checks run in this order, the order of the "Standardised v2 scenarios" page. Nothing is stored unless the request gets a `201`.

| Case | Status | Body |
|---|---|---|
| `version=2` is not requested: no `Accept` version, or `version=1` | `404` | Empty, from routing: v1 has no endpoint on this path |
| A `Content-Type` other than JSON | `415` | Empty |
| No or invalid credentials | `401` | Empty |
| Credentials without the `write` scope | `403` | Empty |
| A version above 2, or a malformed one | `406` | `detail: "Unsupported API version"` (spec 0004) |
| Malformed JSON, a value of the wrong JSON type, or an empty body | `400` | Problem details with a `detail`, as the v2 create of an organisation |
| A rule of "The request" is broken, including a `service` other than `RPD` in any case | `400` | Validation problem details keyed by JSON path (Jira Scenario 4) |
| No organisation has the `operatorOrganisationId` | `400` | Validation problem details with "No organisation has this id." under `complianceScheme.operatorOrganisationId` (Jira Scenario 6) |
| A scheme with the same four values is stored | `409` | Problem details, below (Jira Scenario 2) |
| Otherwise | `201` | The stored scheme (Jira Scenarios 1, 3 and 5) |
| An unexpected failure | `500` | Problem details with no internal information |

Any stored organisation can be the operator. Whether an organisation is approved as an operator is not checked, and the operator's own `regulatorNation` plays no part: one operator has a scheme in each nation (Decisions, "Operator").

### What counts as a duplicate

A request is a duplicate when a stored scheme has the same `operatorOrganisationId`, `service` and `regulatorNation`, and a `name` that is equal once both are trimmed and compared without regard to case. So " packaging compliance scheme " is a duplicate of "Packaging Compliance Scheme". The service is compared as stored, in upper case, so a request with `rpd` is a duplicate of a scheme first sent with `RPD`. The nation is compared as stored too, so `gb-eng` names the same nation as `GB-ENG`. Spaces inside a name are not changed: "Packaging  Scheme" with two spaces is another name.

A scheme that differs in any one of the four values is not a duplicate: the same name, operator and service in another nation, a second name for the same operator, service and nation, and the same name under another operator each give `201` and a separate id.

Every stored scheme counts, whatever its `valid_to`. No endpoint sets `valid_to` on a scheme.

### The `409` response

For a duplicate, nothing is stored and the response is:

- Status `409 Conflict`.
- Header `Location: /compliance-schemes/{existingId}`.
- A problem details body (`application/problem+json`), in the pattern of spec 0008:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.10",
  "title": "Compliance scheme already exists",
  "status": 409,
  "detail": "A compliance scheme with this operatorOrganisationId, service, regulatorNation and name already exists.",
  "complianceSchemeId": "0199c0f6-2a3b-7d4e-8f5a-6c7d8e9f0a1b"
}
```

`complianceSchemeId` is the id of the stored scheme. The body repeats none of its details and carries the `traceId` of every v2 problem details body.

The duplicate check is last, so a caller without the `write` scope learns nothing about which schemes are stored, and an invalid request that names a stored scheme gets `400`.

### Persistence

A new `IComplianceSchemeService` with `ComplianceSchemeService` (`src/Api/Services`). Its one method, `CreateAsync(ComplianceScheme scheme, CancellationToken cancellationToken)`, returns a closed set of records, as `CreateOrganisationResult` does:

```csharp
public abstract record CreateComplianceSchemeResult;
public sealed record ComplianceSchemeCreated(ComplianceScheme Scheme) : CreateComplianceSchemeResult;
public sealed record OperatorOrganisationNotFound : CreateComplianceSchemeResult;
public sealed record ComplianceSchemeAlreadyExists(Guid ExistingId) : CreateComplianceSchemeResult;
```

`ComplianceSchemeAlreadyExists` arrives with slice 5. The handler maps the request to the entity, calls `CreateAsync` once and matches the result.

- **The entity.** `id` is `Guid.CreateVersion7()`; `name` is the trimmed value; `regulator_nation` is the code as the `RegulatorNation` enum writes it, so `gb-eng` is stored as `GB-ENG`; `service` is the code that `WasteServiceCodes.Find` resolves, as `WasteServiceCodes.All` holds it, so `rpd` is stored as `RPD`, as the add-subsidiaries endpoint stores it from slice 1; `valid_from` is `ILondonClock.Today`, read by the handler as the create of an organisation does; `valid_to` is null; `created_at` and `updated_at` come from `TimestampInterceptor`.
- **Reads**, untracked, through EF Core LINQ: whether an organisation has the operator id; then, from slice 5, the id of the stored scheme with the same four values. The name is compared in the database, `lower(name) = lower(@name)`, so the look-up and the unique index apply the same comparison.
- **Write.** One new `compliance_scheme` row in one save. No explicit transaction is opened.
- **Concurrency.** Two requests with the same new scheme can both miss the look-up; the later save fails on `ux_compliance_scheme_identity`. The service clears the change tracker, looks up the scheme that now holds the four values and returns `ComplianceSchemeAlreadyExists` with its id. It does not retry: a clashing scheme can never be stored. If that look-up finds no scheme, the failure is thrown.
- **A missing operator at save time.** A save that fails on the foreign key, because the organisation was removed after the look-up, is thrown and gives `500`. No endpoint deletes an organisation.

Nothing is written to MongoDB.

### Logging

One `Information` entry for a stored scheme, "Created compliance scheme with id '{ComplianceSchemeId}'", and one for a refused duplicate, "Create refused: compliance scheme '{ComplianceSchemeId}' already holds these values", on both paths to a `409`. Only ids are logged: never the name or the request body (`rules/shared/security-logging.md`).

### Schema: Liquibase changelog

A new file, `changelog/db.changelog-1.9.xml`, is included at the end of `changelog/db.changelog.xml`. No published changeset is edited. The table follows the Miro board's `ComplianceScheme` as read on 23 December 2026, with the conventions of spec 0003 (snake_case, `text`, ids set by the application, `ON DELETE RESTRICT`, no database defaults) and `date` validity columns as spec 0014 decided (Decisions, "Beyond the board").

`compliance_scheme`: one row for each compliance scheme.

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | `uuid` | No | Primary key |
| `operator_organisation_id` | `uuid` | No | The operator. `fk_compliance_scheme_operator_organisation` to `organisation (id)` |
| `name` | `text` | No | `ck_compliance_scheme_name`: `btrim(name) <> ''`. The API checks the length |
| `service` | `text` | No | The code in upper case, as `subsidiary.service` holds it from slice 1. `ck_compliance_scheme_service`: `service IN ('RPD')` |
| `regulator_nation` | `text` | No | `ck_compliance_scheme_regulator_nation`: one of the four codes |
| `valid_from` | `date` | No | The London date the scheme was stored |
| `valid_to` | `date` | Yes | Not written by this story. `ck_compliance_scheme_valid_to`: `valid_to IS NULL OR valid_to >= valid_from` |
| `created_at`, `updated_at` | `timestamptz` | No | |

| Changeset | Change | Rollback |
|---|---|---|
| `1.9-create-compliance-scheme` | `createTable` | Automatic |
| `1.9-fk-compliance-scheme-operator-organisation` | The foreign key, `onDelete="RESTRICT"` | Automatic |
| `1.9-ck-compliance-scheme-name`, `-service`, `-regulator-nation`, `-valid-to` | `sql`: the four checks above | Drop the constraint |
| `1.9-ux-compliance-scheme-identity` | `sql`: `CREATE UNIQUE INDEX ux_compliance_scheme_identity ON compliance_scheme (operator_organisation_id, service, regulator_nation, lower(name));` | `DROP INDEX` |
| `1.9-tag-v1.9.0` | `tagDatabase` `v1.9.0` | Automatic |

The unique index starts with `operator_organisation_id`, so it also serves look-ups by operator and no separate index is added. Run `dotnet csharpier check .` locally after editing the changelog. The file is 1.9 because slice 1 adds 1.8. If another story publishes a changelog first, both take the next numbers.

The entity follows the schema. EF Core cannot declare an index over an expression, so `ComplianceSchemeConfiguration` does not declare `ux_compliance_scheme_identity` and carries a comment that says so; the integration tests prove the index.

### The service in upper case, for subsidiaries too

`subsidiary.service` and `compliance_scheme.service` hold the service code in upper case, `RPD`, and a response that holds a service returns it as stored (Decisions, "Service as stored").

- **The code.** `WasteServiceCodes.Rpd` becomes `"RPD"`. `Find` still ignores case, so `POST` and `GET /organisations/{id}/subsidiaries/{service}` accept `rpd`, `Rpd` and `RPD` as before, and the add stores `RPD`.
- **Stored links.** A new file, `changelog/db.changelog-1.8.xml`, included at the end of `changelog/db.changelog.xml`:

| Changeset | Change | Rollback |
|---|---|---|
| `1.8-subsidiary-service-upper-case` | `sql`, three statements in the one changeset, so in one transaction: drop `ck_subsidiary_service`; `UPDATE subsidiary SET service = upper(service);`; add `ck_subsidiary_service CHECK (service IN ('RPD'))` | The reverse: drop the check, `UPDATE subsidiary SET service = lower(service);`, add the check of changelog 1.6 |
| `1.8-tag-v1.8.0` | `tagDatabase` `v1.8.0` | Automatic |

- **Indexes.** `ux_subsidiary_current` and the other indexes that hold `service` are not changed: every row changes the same way, so no two rows collide.
- **What a caller sees.** No subsidiaries response holds the service, so no response body changes. `/openapi/v2.json` lists `RPD` as the value of the `service` path parameter, and the log entries of `SubsidiaryService` name `RPD`.
- **Release.** The new check refuses `rpd` and the old one refuses `RPD`, so changelog 1.8 and the image that writes `RPD` go out together (Risks).

### `regulatorNation` in any case on `POST /organisations`

The new endpoint and the v2 `POST /organisations` apply one rule to `regulatorNation`: any case is accepted, and the upper case code is stored and returned (Decisions, "Nation matching").

- **Validation.** `JsonEnumValueAttribute<T>` compares without regard to case (`StringComparer.OrdinalIgnoreCase`) for every use; its summary says so. Its one use today is `OrganisationRequest.RegulatorNation`, so `gb-eng` and `Gb-Eng` pass. A value outside the four codes stays a `400` with the same message.
- **The stored value.** `EnumExtensions` gains a look-up from a value in any case to the JSON value of the enum member, for example `gb-eng` to `GB-ENG`. `CreateOrganisationExtensions.ToEntity` stores `regulator_nation` through it, which `ck_organisation_regulator_nation` requires. The response already reads the stored value into the `RegulatorNation` enum, so it returns `GB-ENG`.
- **Unchanged.** `organisationType`, which `OrganisationTypeCodeAttribute` matches exactly, every other member, the duplicate rule of spec 0008, and the OpenAPI document: the schema still lists the four codes.

### OpenAPI

`/openapi/v2.json` gains `POST /compliance-schemes` under the tag "Compliance schemes": the request and `201` schemas, the `400` and `500` responses, and the `Accept` header and `406` that `AcceptHeaderOperationTransformer` adds. A new `CreateComplianceSchemeSchemaTransformer` gives `operatorOrganisationId` `format: uuid`, `service` the values of `WasteServiceCodes.All` and `regulatorNation` its four values, and `name` gets `maxLength: 100` from its attribute. Slice 5 adds the `409` with a schema that names `complianceSchemeId`, and the sentence about duplicates in the description.

The description reads, from slice 5: "Create a compliance scheme for an operator, a service and a regulator nation. The service and the regulator nation are accepted in any case; both are returned in upper case. The operator is a stored organisation; an operatorOrganisationId that no organisation has gives 400. A scheme with the same operator, service, regulator nation and name, compared without regard to case, gives 409 with the id of the existing scheme in complianceSchemeId and in the Location header." Slice 4 has the first three sentences.

`OpenApiTests.OpenApiV2_VerifyAsExpected` is re-verified in slices 1, 4 and 5 after its diff is read. `/openapi/v1.json` does not change.

### Code layout

| Path | Slice | Change |
|---|---|---|
| `changelog/db.changelog-1.8.xml`, `db.changelog.xml` | 1 | "The service in upper case, for subsidiaries too" |
| `src/Api/Data/Postgres/WasteServiceCodes.cs` | 1 | `Rpd` is `"RPD"`; the summary says the codes are stored in upper case |
| `README.md` | 1 | "Postgres schema changes" gains a paragraph for changelog 1.8 |
| `changelog/db.changelog-1.9.xml`, `db.changelog.xml` | 2 | "Schema: Liquibase changelog" |
| `src/Api/Data/Postgres/Entities/ComplianceScheme.cs` | 2 | New entity with its configuration: `ITimestamped`, `ValidFrom` and `ValidTo` as `DateOnly`, the foreign key with `DeleteBehavior.Restrict` |
| `src/Api/Data/PostgresDbContext.cs` | 2 | `ComplianceSchemes`, the configuration, and the table named in the summary |
| `src/Api/Data/Postgres/WasteServiceCodes.cs` | 2 | The summary names `ck_compliance_scheme_service` beside `ck_subsidiary_service`: a new service is one entry here and one changeset for both checks |
| `tests/Api.IntegrationTests/PostgresTestDataFixture.cs` | 2 | `compliance_scheme` added to the `TRUNCATE` |
| `doc/constraints.md`, `README.md` | 2 | The sentence that lists the tables the Postgres integration tests empty names `compliance_scheme`; "Postgres schema changes" gains a paragraph for changelog 1.9 |
| `src/Api/Dtos/Attributes/JsonEnumValueAttribute.cs`, `src/Api/Extensions/EnumExtensions.cs`, `src/Api/Mapping/CreateOrganisationExtensions.cs` | 3 | The attribute ignores case; the look-up from a value in any case to the JSON value of the enum; `ToEntity` stores `regulator_nation` through it |
| `src/Api/Dtos/` | 4 | `CreateComplianceSchemeRequest` (`complianceScheme`), `ComplianceSchemeRequest`, `CreateComplianceSchemeResponse` (`complianceScheme`), `ComplianceSchemeResponse` |
| `src/Api/Dtos/Attributes/WasteServiceCodeAttribute.cs` | 4 | Accepts a string that, once trimmed, `WasteServiceCodes.Find` resolves to a code, so case is ignored; a null passes, as `JsonEnumValueAttribute` does |
| `src/Api/Dtos/Validation/CreateComplianceSchemeRequestValidator.cs` | 4 | The rules of "The request" through `JsonPathValidator`, keyed by JSON path |
| `src/Api/Endpoints/ComplianceSchemes/Post.cs` | 4 | `MapComplianceSchemesPost`: `MapPost("/compliance-schemes", Handle)` with `.WithName("CreateComplianceScheme")`, `.WithTags("Compliance schemes")`, summary and description, `.Produces<CreateComplianceSchemeResponse>(201)`, `.ProducesValidationProblem()`, `.ProducesProblem(500)`, `.RequireAuthorization(PolicyNames.Write)`, `.WithApiVersions(2)`, `.DisableValidation()` and `.AddEndpointFilter<CreateComplianceSchemeValidationFilter>()`. The `Location` path is built in one private method. Slice 5 adds the `409` |
| `src/Api/Endpoints/ComplianceSchemes/CreateComplianceSchemeValidationFilter.cs`, `CreateComplianceSchemeSchemaTransformer.cs` | 4 | The filter that runs the validator; the transformer of "OpenAPI" |
| `src/Api/Mapping/ComplianceSchemeExtensions.cs` | 4 | The request to the entity, with the service and the nation as their stored codes; the entity to the response item; the `400` errors of a missing operator |
| `src/Api/Services/IComplianceSchemeService.cs`, `ComplianceSchemeService.cs`, `CreateComplianceSchemeResult.cs` | 4, 5 | Slice 4: the operator look-up, the save and the first log entry. Slice 5: the duplicate look-up, the violation handling, `ComplianceSchemeAlreadyExists` and the second log entry |
| `src/Api/Endpoints/Endpoints.cs`, `src/Api/Program.cs` | 4 | `MapComplianceSchemesPost()`; the service and the schema transformer registered |
| `src/Api/Dtos/CreateComplianceSchemeConflictResponse.cs`, `src/Api/Endpoints/ComplianceSchemes/Post.cs` | 5 | The typed `409` body with `complianceSchemeId`, the handler arm that returns it with `Location`, `.Produces<CreateComplianceSchemeConflictResponse>(409, "application/problem+json")`, and the full description |

Apart from the stored service code of subsidiaries and the nation rule of `POST /organisations`, no existing endpoint, DTO, service or Mongo index changes. No NuGet package is added. A comment that records one of these decisions points at "spec 0017, Decisions".

### Tests

`*.verified.*` snapshots are frozen artefacts. The only existing snapshot that changes on purpose is `OpenApiTests.OpenApiV2_VerifyAsExpected`, in slices 1, 4 and 5. Two existing tests change their expectation: `WasteServiceCodesTests`, where the code becomes `RPD`, in slice 1, and `ValidationAttributeTests.JsonEnumValue_ShouldRejectAnythingElse`, which loses its `gb-eng` case and whose `England` and `0` cases move to `EnumExtensionsTests`, in slice 3. A test that writes the stored code as the literal `"rpd"` takes `WasteServiceCodes.Rpd` in slice 1. The update of rows that already exist has no automated test, because the stack applies the changelog to an empty database: it is run once by hand, forward and rollback, against a database that holds an `rpd` link, and the pull request records the result. Test data is synthetic: scheme names are made up, and operators are organisations the test creates through the v2 `POST /organisations`, with Companies House numbers from `CompaniesHouseNumbers.Generate` or a type that has none.

| Project | Slice | Test |
|---|---|---|
| `Api.Tests` (`Data/WasteServiceCodesTests.cs`) | 1 | `All` is `RPD`; `Find` gives `RPD` for `rpd`, `Rpd` and `RPD` and nothing for another value |
| `Api.Tests` (`Endpoints/Organisations/Subsidiaries/PostTests.cs`, `GetTests.cs`; `Endpoints/OpenApi/OpenApiTests.cs`) | 1 | One case for each endpoint: a path with `rpd` passes `RPD` to the service. The existing path cases keep their expectations. v2 snapshot re-verified: the path parameter lists `RPD` |
| `Api.IntegrationTests` (`Scenarios/DatabaseChangelogTests.cs`, `SubsidiarySchemaTests.cs`, `AddSubsidiariesTests.cs`, `GetSubsidiariesTests.cs`) | 1 | The `v1.8.0` tag. `ck_subsidiary_service` accepts every code in `WasteServiceCodes.All` and refuses lower case `rpd`. A subsidiary added through a path with `rpd` is stored with `RPD`, and a `GET` whose path says `rpd` returns it |
| `Api.Tests` (`Data/PostgresDbContextModelTests.cs`) | 2 | The table and its columns, `valid_from` and `valid_to` as dates, the key set by the application, and the foreign key with restrict |
| `Api.IntegrationTests` (`Scenarios/DatabaseChangelogTests.cs`) | 2 | The `v1.9.0` tag; the context maps seven entities |
| `Api.IntegrationTests` (new `Scenarios/ComplianceSchemeSchemaTests.cs`) | 2 | A scheme is stored and read back through `PostgresDbContext` with `created_at` and `updated_at` set and `valid_from` as given. `ux_compliance_scheme_identity` rejects a second row with the same four values when the name differs only in case, which covers the exact same name too, and accepts a row that differs in the nation, in the name or in the operator. A blank name, a service of `DWT`, a service of lower case `rpd`, a nation outside the four and a `valid_to` before `valid_from` are each rejected; every code in `WasteServiceCodes.All` is accepted. An operator id that no organisation has is rejected, and an organisation with a scheme cannot be deleted. The fixture's `TRUNCATE` needs no test of its own: it has no `CASCADE`, so without `compliance_scheme` in its list it fails at the start of the run |
| `Api.Tests` (`Dtos/ValidationAttributeTests.cs`; the tests of `EnumExtensions` and of `CreateOrganisationExtensions`) | 3 | `JsonEnumValueAttribute`: `gb-eng` and ` gb-eng ` pass; `GB-XXX` and an empty value fail; the message is unchanged. The look-up gives `GB-ENG` for `gb-eng` and `Gb-Eng`, and nothing for `GB-XXX`, a member name or a number. `ToEntity` stores `GB-WLS` for `gb-wls` |
| `Api.Tests` (`Endpoints/Organisations/PostTests.cs`) | 3 | A body with `gb-eng` passes the filter and gives `201`. The refused values are covered by the unit tests of the attribute and the look-up |
| `Api.IntegrationTests` (`Scenarios/CreateOrganisationTests.cs`) | 3 | What needs the stack: an organisation sent with `gb-sct` gives `201`, its row holds `GB-SCT` under `ck_organisation_regulator_nation`, and the response returns `GB-SCT` |
| `Api.Tests` (new `Dtos/CreateComplianceSchemeRequestValidatorTests.cs`; `Dtos/ValidationAttributeTests.cs`) | 4 | The full set of cases of the body rules: each rule of "The request" with its JSON path key and message; several failures report every key; values with spaces round them, and a service and a nation in another case, are accepted; a GUID in upper case and without hyphens is accepted; a name of 100 characters passes and one of 101 fails; a name that holds a null character fails. `WasteServiceCodeAttribute` on its own: null passes. The validator cases and `WasteServiceCodesTests` cover its other values |
| `Api.Tests` (new `Services/ComplianceSchemeServiceTests.cs`, `Mapping/ComplianceSchemeExtensionsTests.cs`) | 4 | A missing operator gives `OperatorOrganisationNotFound` and saves nothing; a stored operator gives `ComplianceSchemeCreated`, one row with the values of "Persistence", and the log entry with the id only. The mapping trims the name, turns a service of `rpd` into `RPD` and a nation of `gb-eng` into `GB-ENG`, sets `valid_from` from the date given and leaves `valid_to` null; the response item has the five members |
| `Api.Tests` (new `Endpoints/ComplianceSchemes/PostTests.cs`, with a substitute `IComplianceSchemeService`) | 4 | `ComplianceSchemeCreated`: `201`, the `Location` header and a Verify snapshot of the body. `OperatorOrganisationNotFound`: `400` under `complianceScheme.operatorOrganisationId`. An invalid body: `400` and the service is not called. No credentials: `401`. A read-only client: `403`. No version and `version=1`: `404`. `version=3`: `406` |
| `Api.Tests` (`Endpoints/OpenApi/OpenApiTests.cs`) | 4, 5 | v2 snapshot re-verified; v1 snapshot unchanged |
| `Api.IntegrationTests` (new `Scenarios/CreateComplianceSchemeTests.cs`) | 4 | What needs the stack. Jira Scenario 1: an operator is created, then the scheme: `201`, the body, `Location`, and one `compliance_scheme` row with the trimmed name, the operator, the service as `RPD` although `rpd` was sent, the nation, `valid_from` today's London date and `valid_to` null. An unknown operator: `400` under its key and no row (Jira Scenario 6). One invalid body, a `service` of `dwt`: `400` and no row (Jira Scenario 4) |
| `Api.Tests` (`Services/ComplianceSchemeServiceTests.cs`, `Endpoints/ComplianceSchemes/PostTests.cs`) | 5 | With the look-up replaced: a stored scheme gives `ComplianceSchemeAlreadyExists` with its id, saves nothing and logs the refusal with the id only; a violation of `ux_compliance_scheme_identity` gives `ComplianceSchemeAlreadyExists` after a fresh look-up; a violation whose holder is gone is thrown. `ComplianceSchemeAlreadyExists` gives `409`, the problem details body, `complianceSchemeId` and the `Location` header |
| `Api.IntegrationTests` (new `Scenarios/DuplicateComplianceSchemeTests.cs`) | 5 | The full set of cases of "What counts as a duplicate", here because the comparison runs in Postgres. The same request twice: `409`, `complianceSchemeId` and `Location` equal the first `201`'s id, and the row count is unchanged (Jira Scenario 2). The name in another case with spaces round it, and the service or the nation sent in another case: `409` each. Another nation (Jira Scenario 3), another name (Jira Scenario 5) and another operator: `201` each with its own id. Ten concurrent identical requests: one `201`, nine `409`s naming its id, one row. With the scheme stored, an invalid request gets `400` and the read-only client gets `403` with an empty body |
| `Api.V1.Tests` | all | No test or snapshot changes; every test passes as it is |

### Work breakdown

Five pull requests, cut at five seams: the stored service code that subsidiaries and schemes share, the new table, the nation rule that `POST /organisations` and the new endpoint share, the thinnest path that creates a scheme, and the duplicate rule (Decisions, "Five slices"). Slice 3 depends on no earlier slice. Criterion 12 holds for every slice.

| Slice | Work | Criteria | Size | Verified by |
|---|---|---|---|---|
| 1 | Service in upper case. "The service in upper case, for subsidiaries too": `WasteServiceCodes.Rpd`, `db.changelog-1.8.xml` and its include, the README paragraph for 1.8, and the re-verified v2 snapshot. Stops there: no compliance scheme table or code | 11 | `well within the guide` | The code and its look-up, full cases: unit, `WasteServiceCodesTests` in `Api.Tests`. The two subsidiaries endpoints: one case each with `rpd` in the path, in `PostTests` and `GetTests` in `Api.Tests`. The document: `OpenApiTests` in `Api.Tests`. The check, the stored value and the read, which need Postgres: `SubsidiarySchemaTests`, `AddSubsidiariesTests`, `GetSubsidiariesTests` and `DatabaseChangelogTests` in `Api.IntegrationTests`. The update of existing rows: by hand, recorded in the pull request. `Api.V1.Tests` unchanged; the full gate |
| 2 | Schema. "Schema: Liquibase changelog": `db.changelog-1.9.xml` and its include, the `ComplianceScheme` entity, `PostgresDbContext`, the `WasteServiceCodes` summary, `compliance_scheme` in the fixture's `TRUNCATE` and in the two sentences that list the emptied tables, and the README paragraph for 1.9. Stops there: no DTO, service, endpoint or OpenAPI change | 9 | `well within the guide` | The model: unit, `PostgresDbContextModelTests` in `Api.Tests`. The table, its checks, the foreign key and the unique index, full cases, which need Postgres: `ComplianceSchemeSchemaTests` and `DatabaseChangelogTests` in `Api.IntegrationTests`, where Liquibase applies `v1.9.0`. The clearing: the fixture, which runs it before every integration run. `Api.V1.Tests` unchanged; the full gate |
| 3 | Nation in any case. "`regulatorNation` in any case on `POST /organisations`": `JsonEnumValueAttribute` ignores case, the look-up in `EnumExtensions`, and `CreateOrganisationExtensions.ToEntity` stores the upper case code. Stops there: no compliance scheme code and no OpenAPI change | 10 | `well within the guide` | The attribute and the look-up, full cases: unit, `ValidationAttributeTests` and the `EnumExtensions` tests in `Api.Tests`. The stored value: unit, the `CreateOrganisationExtensions` tests in `Api.Tests`. The endpoint: one succeeding case with `gb-eng` in `PostTests` in `Api.Tests`. The row under the check constraint and the response, which need Postgres: one case in `CreateOrganisationTests` in `Api.IntegrationTests`. `Api.V1.Tests` unchanged; the full gate |
| 4 | Create. "The request", "The response", "Outcomes and errors" without the `409` row, "Persistence" without the duplicate look-up and the violation handling, the first entry of "Logging", and "OpenAPI" without the `409`: the DTOs, `WasteServiceCodeAttribute`, the validator and filter, `Post.cs`, the schema transformer, the mapping, `IComplianceSchemeService` with `ComplianceSchemeCreated` and `OperatorOrganisationNotFound`, and the registrations. Stops there: a duplicate fails on `ux_compliance_scheme_identity` and gets `500` until slice 5 | 1 to 5 | `over the guide: one endpoint with its rules, storage and OpenAPI document; the request rules alone would have no caller, and well over half of the lines are tests` | The body rules, full cases: unit, `CreateComplianceSchemeRequestValidatorTests` and `ValidationAttributeTests` in `Api.Tests`. The operator rule and what is stored and logged: unit, `ComplianceSchemeServiceTests` and `ComplianceSchemeExtensionsTests` in `Api.Tests`. The endpoint, one succeeding case and one refused case per route (`400` from the filter, `400` from the service result, `401`, `403`, `404`, `406`): `PostTests` in `Api.Tests`. The document: `OpenApiTests` in `Api.Tests`. The stored row, the unknown operator against stored data and one refused body: `CreateComplianceSchemeTests` in `Api.IntegrationTests`. `Api.V1.Tests` unchanged; the full gate |
| 5 | Duplicate. "What counts as a duplicate", "The `409` response", the duplicate look-up and "Concurrency" of "Persistence", the second entry of "Logging", and the `409` of "OpenAPI": `ComplianceSchemeAlreadyExists`, the service changes, `CreateComplianceSchemeConflictResponse`, the handler arm with `Location`, the full description and the re-verified v2 snapshot | 6 to 8 | `well within the guide` | The branches of the service (look-up hit, index violation, missing holder) and the log entry: unit, `ComplianceSchemeServiceTests` in `Api.Tests`. The `409` route of the endpoint: one case in `PostTests` in `Api.Tests`. The document: `OpenApiTests` in `Api.Tests`. The duplicate rule, full cases, the race and the check order against stored data, which need Postgres: `DuplicateComplianceSchemeTests` in `Api.IntegrationTests`. `Api.V1.Tests` unchanged; the full gate |

## Acceptance Criteria

- [ ] 1. A v2 `POST /compliance-schemes` with a name, a stored organisation's id as `operatorOrganisationId`, `service` `RPD` and a `regulatorNation`, each in any case, returns `201` with `Location: /compliance-schemes/{id}` and a `complianceScheme` item that holds `id`, `name`, `operatorOrganisationId`, `service` and `regulatorNation` and no other member, with `service` as `RPD` and `regulatorNation` as its upper case code (Jira Scenario 1).
- [ ] 2. That request stores one `compliance_scheme` row with a UUIDv7 `id`, the trimmed `name`, the operator, the service as `RPD` and the nation as its upper case code whatever case was sent, `valid_from` equal to today's date in London, `valid_to` null, and `created_at` and `updated_at` set. One `Information` entry is logged with the scheme id and without the name.
- [ ] 3. A missing `complianceScheme` or member, a blank `name`, a `name` over 100 characters, a `name` that holds a null character, an `operatorOrganisationId` that is not a GUID, a `regulatorNation` outside the four codes and a `service` other than `RPD`, both compared without regard to case, each return `400` validation problem details with the message of "The request" under the member's JSON path; every failing member is reported, the service is not called and no row is stored (Jira Scenario 4). An `operatorOrganisationId` that no organisation has returns `400` with "No organisation has this id." under `complianceScheme.operatorOrganisationId`, and no row is stored (Jira Scenario 6).
- [ ] 4. A caller without valid credentials gets `401` and one without the `write` scope `403`, both with an empty body; a request with no version or with `version=1` gets `404` with an empty body; a version above 2 gets `406`. None stores a row.
- [ ] 5. `/openapi/v2.json` documents `POST /compliance-schemes` with its request and `201` schemas, `maxLength: 100` on `name`, `format: uuid` on `operatorOrganisationId`, the values of `service` and `regulatorNation`, and the `400` response; `/openapi/v1.json` is unchanged.
- [ ] 6. A request whose operator, service, regulator nation and name equal those of a stored scheme returns `409` with problem details titled "Compliance scheme already exists", `complianceSchemeId` set to the stored scheme's id and `Location: /compliance-schemes/{that id}`; no row is added or changed, the refusal is logged with that id and without the name, and `/openapi/v2.json` documents the `409` with `complianceSchemeId` (Jira Scenario 2). Validation and authorisation come before the duplicate check: with a scheme stored, an invalid request that names it returns `400`, and a caller without the `write` scope gets `403` with an empty body.
- [ ] 7. The name is compared after trimming and without regard to case, and all four values decide: " packaging scheme " is a duplicate of a stored "Packaging Scheme", as is the same scheme sent with the service or the nation in another case, while the same name, operator and service in another nation, another name for the same operator, service and nation, and the same name under another operator each return `201` with a separate id (Jira Scenarios 3 and 5).
- [ ] 8. Concurrent identical requests for a new scheme store one row: one returns `201`, and every other returns `409` naming that scheme's id.
- [ ] 9. Changelog `db.changelog-1.9.xml` adds `compliance_scheme` with its foreign key to `organisation`, its four checks and the unique index `ux_compliance_scheme_identity`, and tags `v1.9.0`. The database rejects a second row with the same four values whatever the case of the name, a blank name, an unknown service or nation, a service in lower case, an unknown operator and the deletion of an operator that has a scheme. The integration test fixture empties the table. No published changelog is edited.
- [ ] 10. A v2 `POST /organisations` with `regulatorNation` in another case, such as `gb-eng`, returns `201`, and the organisation is stored and returned with the upper case code, `GB-ENG`. A value outside the four codes still returns `400` with the same message, and `organisationType` is still matched exactly.
- [ ] 11. Subsidiaries hold the service in upper case: changelog `db.changelog-1.8.xml` turns every stored `subsidiary.service` into upper case, replaces `ck_subsidiary_service` with `service IN ('RPD')`, which refuses `rpd`, and tags `v1.8.0`. A v2 add-subsidiaries request stores `RPD` whatever case its path used, the `POST` and `GET` subsidiaries paths accept the service in any case and return the bodies they returned before, and `/openapi/v2.json` lists `RPD` for the path parameter.
- [ ] 12. Nothing else changes: `Api.V1.Tests` passes with no test or snapshot changed, the existing tests keep their expectations apart from the re-verified v2 OpenAPI snapshot, the entity count of `DatabaseChangelogTests`, the foreign key count of `PostgresDbContextModelTests`, the code in `WasteServiceCodesTests` and the `gb-eng`, `England` and `0` cases of `ValidationAttributeTests`, the last two moved to `EnumExtensionsTests`, no EF Core migration and no NuGet package is added, and the full gate passes after every slice.

## Out of Scope

- A scheme's state and its lifecycle, including approval by the regulators (MAV-133, Out of scope). The table has no state column.
- Approving an organisation as a compliance scheme operator, and any check that an operator is approved.
- Creating the operator organisation: the v2 `POST /organisations` does that.
- Retrieving a scheme: MAV-68. Listing schemes.
- Members: adding (MAV-70), removing (MAV-69) and retrieving them (MAV-67). No member can be supplied on create.
- Updating or ending a scheme.
- A service other than `RPD`.
- Migrating the existing compliance schemes and their organisations.
- A `service` member in a subsidiaries response: none holds the service today, and none is added.
- Any other change to `POST /organisations`: `organisationType` and every other member keep their rules.
- A v1 endpoint on this path.

## Decisions

| Topic | Decision |
|---|---|
| Version | Version 2 only (author, 23 December 2026). The path is new, so a request without `version=2` gets `404` from routing, as the add-subsidiaries endpoint does. The story's "Versioning" line still describes adding a version to an existing endpoint |
| Service | Only `RPD`, in any case, is accepted, and another value is a `400` (author and MAV-133 Scenario 4, 23 December 2026). The story's earlier scenario for a second service was removed |
| Service matching | `service` is accepted in any case (author, 23 December 2026), as the `service` of a path is (spec 0010) |
| Nation matching | `regulatorNation` is accepted in any case on `POST /compliance-schemes` and on the v2 `POST /organisations` (author, 23 December 2026), and stored and returned as the code the `RegulatorNation` enum writes, `GB-ENG`, which the check constraints of both tables accept. This supersedes spec 0005, which checks the value "trimmed, exact case"; spec 0005 is not edited. `JsonEnumValueAttribute` ignores case for every use, and `OrganisationRequest` is its one use today. `organisationType` stays matched exactly: it was not asked for (assumption of this spec) |
| Service as stored | The service is stored in upper case, `RPD`, and returned as stored, for compliance schemes and for subsidiaries (author, 23 December 2026). This supersedes spec 0010, which stores `subsidiary.service` in lower case; spec 0010 is not edited. `WasteServiceCodes` holds `RPD`, and changelog 1.8 turns the stored links into upper case and replaces `ck_subsidiary_service`. The subsidiaries paths still accept any case. No subsidiaries response holds the service, so for subsidiaries "returned as stored" changes only the value in the OpenAPI document, and no response gains a `service` member (author, 23 December 2026) |
| Operator | Any stored organisation is accepted as the operator. Approval is out of scope (MAV-133, 23 December 2026), and this service stores no approval. The operator's own regulator nation is not compared with the scheme's: MAV-133 Scenario 3 gives one operator a scheme in two nations. An organisation with a `valid_to` is not treated differently: no endpoint sets one |
| Unknown operator | `400` validation problem details with "No organisation has this id." under the member's JSON path, the pattern of spec 0010 (author, 23 December 2026) |
| `409` body | The pattern of spec 0008: typed problem details with the existing id, here `complianceSchemeId`, and none of the stored details (author, 23 December 2026) |
| Identity | Operator, service, name and regulator nation; "scheme" in the rules means the name (MAV-133, Open questions, answered 23 December 2026) |
| Name comparison | Trimmed and without regard to case (author, 23 December 2026). The name is stored as first sent, trimmed. Spaces inside a name are kept as sent (assumption of this spec) |
| Name length | At most 100 characters (author, 23 December 2026), checked by the API only, as the 255 of spec 0005 is |
| Null character in `name` | A `name` that holds the null character, U+0000, is a `400` with "The name field must not contain a null character." under `complianceScheme.name` (author, 30 December 2026). Postgres cannot store that character in `text`: without the rule the save fails and the request gets `500`, as a request against the local stack showed on 30 December 2026. The other three members cannot carry it, because each is matched against a closed set of codes or parsed as a GUID. The rule is in `ComplianceSchemeRequest.Validate`, so it is reported with the other failing members. The free-text members of the v2 `POST /organisations` have the same gap, and closing it there is out of scope ("Any other change to `POST /organisations`") |
| Every stored scheme counts | The duplicate check and the unique index ignore `valid_to`, as spec 0008 does for organisations: nothing ends a scheme yet. A story that ends a scheme decides whether its name can be used again (assumption of this spec) |
| Response members | The five members of MAV-133 Scenario 1 and no other (author, 23 December 2026). `valid_from`, `valid_to`, `created_at` and `updated_at` are stored and not returned, unlike the organisation responses |
| `valid_from` | Today's date in London when the scheme is stored (author's review of 23 December 2026, not objected to), from `ILondonClock` as spec 0014 decided for organisations |
| `Location` header | Sent now, on `201` and `409`, as `/compliance-schemes/{id}` (author, 23 December 2026), although the path answers `404` until MAV-68. `Post.cs` builds the path from the literal route, because no route is named yet; MAV-68 can build it from its route name, as the create of an organisation does |
| State | Not stored and not returned (MAV-133, 23 December 2026). MAV-68 still lists `state` in its response; that is MAV-68's to settle |
| Beyond the board | The board shows `ValidFrom` and `ValidTo` as TIMESTAMP and the text columns as VARCHAR. This spec uses `date` (spec 0014) and `text` (spec 0003). It adds what the board does not show: the foreign key with restrict, the four checks and the unique index. Updating the board is the author's |
| Unique index | `ux_compliance_scheme_identity` over the operator, service, nation and `lower(name)`. It makes the rule hold under concurrent requests and serves the look-up. It is in slice 2, with the table |
| Envelope | Request and response are wrapped in `complianceScheme`, as the Confluence contract shows and as `organisation` wraps the create of an organisation |
| Names in code | The operation is `CreateComplianceScheme`, in line with `CreateOrganisation`, so the types are `CreateComplianceSchemeRequest` and `CreateComplianceSchemeResponse`; the story and the contract say "Add". The item `ComplianceSchemeResponse` is named after the resource so that MAV-68 can share it (assumption of this spec) |
| A service of its own | `IComplianceSchemeService`, not an extension of `IPostgresOrganisationService`, as spec 0010 did for subsidiaries |
| Test data clearing | `compliance_scheme` joins the fixture's `TRUNCATE`: it references `organisation`, and the truncate has no `CASCADE` (spec 0009, Decisions, "What to clear") |
| Five slices | Service in upper case, schema, nation in any case, create, duplicate. The author confirmed four on 23 December 2026 and five later that day, when the upper case service for subsidiaries joined the scope: that change is a slice of its own and comes first, because it updates stored data and the new table's check uses the same code |
| Tests renamed or removed in slice 1 | The upper case path cases of `Api.Tests`, `WhenServiceInUpperCase_ShouldAddInTheServiceCode` and `WhenServiceInUpperCase_ShouldReadInTheServiceCode`, are removed: with `RPD` as the stored code they no longer show a change of case, and the integration tests already send `RPD`. The other cases of `PostTests` and `GetTests` already send `rpd` in the path and expect `RPD`, so no table is added. In `Api.IntegrationTests`, `ServiceInUpperCase_ShouldBeStoredInLowerCase` becomes `ServiceInLowerCase_ShouldBeStoredInUpperCase` and sends `rpd`: the other add tests already send `RPD` and check the stored code. `Subsidiary_WithServiceDwt_IsRejectedByCheckConstraint` becomes one table over `dwt`, `DWT` and `rpd`, renamed for a service outside `WasteServiceCodes`. A test writes the expected stored code as `WasteServiceCodes.Rpd`; `WasteServiceCodesTests` alone names the literal `RPD` as a stored code (assumption of the plan for slice 1) |
| By-hand run of changelog 1.8 | The build of slice 1 runs it against the local Compose Postgres: `update-to-tag` to `v1.7.0`, one `rpd` link stored with `psql`, `update`, then `rollback` to `v1.7.0`, with the stored `service` read after each. It notes the outputs in `PROGRESS.md`; the pull request description still records the result (assumption of the plan for slice 1) |
| Look-up and tests of slice 3 | The look-up is `EnumExtensions.FindJsonValue<TEnum>`: it compares the given string with the JSON values of the enum without regard to case and gives the matching JSON value, or null when none matches. It does not trim: `ToEntity` trims first, as it does for every string. A member name such as `England` and a number give null, as the attribute refuses them. `ToEntity` reads a validated request, so the look-up always finds a code there, and no error path is added. The XML summaries of `OrganisationRequest.RegulatorNation` and of the `RegulatorNation` enum are not edited: `/openapi/v2.json` carries them as descriptions, and the document does not change in slice 3. The summary of `JsonEnumValueAttribute` alone says that case is ignored. `JsonEnumValue_ShouldAcceptTheWireNames` gains the lower case rows and becomes `JsonEnumValue_ShouldAcceptTheWireNamesInAnyCase`; the mixed case, member name and number cases are in `EnumExtensionsTests` alone. The new case of `PostTests` checks the status alone, and adds no snapshot: the `CreateOrganisationExtensions` tests cover the stored code. The new case of `CreateOrganisationTests` reads the `regulatorNation` of the response as text, because reading it into the enum would accept any case (assumption of the plan for slice 3) |
| Design and tests of slice 4 | `ComplianceSchemeResponse` returns `regulatorNation` as the `RegulatorNation` enum, as `OrganisationResponseBase` does, and `service` as a string; `CreateComplianceSchemeSchemaTransformer` gives the `service` values to the request and to the response item. The 100 of `name` is `[MaxLength]` on the value as sent, before it is trimmed, as the 255 of spec 0005 is, so `/openapi/v2.json` reads it from the attribute. An empty or blank `service` or `regulatorNation` gets the required message alone, as `regulatorNation` of `POST /organisations` does: when `[Required]` fails, the other attributes of the member do not run. `ComplianceSchemeExtensions.ToEntity` takes the envelope and throws `InvalidOperationException` for a request that has not passed validation, as `SubsidiaryExtensions` does. `ComplianceSchemeService` opens no member for a test (`rules/shared/common-coding.md`, "Rules apart from data access"): `ComplianceSchemeServiceTests` runs the real operator look-up on a context whose connection never opens, with a command interceptor that returns the one row of the look-up, and the context overrides `SaveChangesAsync`; slice 5 replaces its look-up the same way. The endpoint tests of `Api.Tests` cover the routes the Work breakdown lists; the `415` and the unreadable body are framework behaviour that the organisation and subsidiaries endpoint tests cover, and no case is added for them. The schema transformer is registered before the endpoint is mapped, and `Endpoints.MapApiEndpoints` maps it in the step that re-verifies the v2 snapshot, so the snapshot changes once. The integration case of Jira Scenario 1 sends `rpd` and `gb-eng` (assumption of the plan for slice 4) |
| Design and tests of slice 5 | The duplicate look-up is one private method of `ComplianceSchemeService`, called before the save and again after a violation of `ux_compliance_scheme_identity`. The operator look-up stays first: a duplicate always has a stored operator, so the order changes no outcome. The look-up compares the name as `stored.Name.ToLower() == EF.Parameter(scheme.Name).ToLower()`. Without `EF.Parameter`, EF Core lowers the given name in .NET and sends the result as the parameter, so the database would lower the stored side only; with it the SQL is `lower(name) = lower(@name)`, as `ToQueryString` showed on EF Core 10 with Npgsql 10.0.4 on 30 December 2026. A save that fails for any other reason is thrown as in slice 4 and gets no unit test of its own: the Tests table names the three branches. In `ComplianceSchemeServiceTests`, `OperatorLookup` answers only the commands that do not name `compliance_scheme`; a second interceptor, `SchemeLookup`, answers those that do from a queue of ids, in which a null or a missing entry means no row; and `FakeContext` gains a queue of failures, as the one of `PostgresOrganisationServiceTests` has. The look-up hit case checks that the command carries the four values as the entity holds them, so the name is not lowered before it is sent. The handler takes `HttpContext` to set the `Location` header of the `409`, as the create of an organisation does. The `409` case of `PostTests` also checks that the body has a `traceId` member; `TraceIdTests` covers its value. In `DuplicateComplianceSchemeTests`, "no row is added or changed" is checked by reading the operator's rows before and after the second request. The invalid request that names a stored scheme sends the stored name followed by spaces up to 101 characters: once trimmed it is the stored name, and as sent it breaks the length rule. A name with two spaces inside is a row of the `201` cases. The class has its own copies of `PostSchemeAsync` and `StoredSchemesAsync`, a second copy under the rule of three, so `CreateComplianceSchemeTests` is not changed (assumption of the plan for slice 5) |
| Spec number | 0017, the next after 0016 on `main` |

## Open Questions

None open. Both questions of the draft were answered by the author on 23 December 2026: the priority is P1, and no subsidiaries response gains a `service` member (Decisions, "Service as stored").

No question blocks development. The decisions marked "assumption of this spec" are for the review of this spec to confirm.

## Dependencies

- Specs 0005 and 0008, delivered: the create pattern, the validation walk and the typed `409`.
- Spec 0010, delivered: `WasteServiceCodes` and the "No organisation has this id." pattern. Its lower case service code is superseded here.
- Spec 0014, delivered: validity as dates and `ILondonClock`.
- MAV-68 and MAV-70 depend on this story. MAV-68 adds the `GET` that the `Location` header points at.
- Another story that adds a changelog first takes 1.8; slices 1 and 2 then take the next two numbers.
- Unmerged work on the subsidiaries endpoints is rebased onto slice 1, which changes `WasteServiceCodes.Rpd`.
- None on other teams.

## Risks

| Risk | Level | Mitigation |
|---|---|---|
| Any organisation can be made an operator, so a scheme can be stored for an organisation that is not an approved operator | Low | Accepted for this story (MAV-133, Out of scope). The endpoint needs the `write` scope, and approval is a later story |
| The `Location` header points at a path that answers `404` until MAV-68 is merged | Low | Chosen by the author. MAV-68 is next and blocked only by this story; the id is also in the body |
| A duplicate gets `500` between slices 4 and 5 | Low | The unique index stores nothing twice; slice 5 follows directly, and no service consumes the endpoint yet |
| `lower(name)` follows the database's collation, so two names that differ only in the case of a non-ASCII letter may be treated as different | Low | Scheme names are English company names. The look-up and the index use the same expression, so they cannot disagree |
| Changelog 1.8 and the image that writes `RPD` are not live at the same moment. In the gap an add-subsidiaries request fails on the check with `500`, and a `GET` of subsidiaries returns none, because one side says `rpd` and the other `RPD` | Medium | The changelog is published as a migrations artefact versioned with the image. Confirm the release order on the platform before slice 1 is merged, and release it when no client is writing; a failed add can be sent again |
| The update of existing `subsidiary` rows has no automated test | Low | One statement, run by hand forward and rollback against a database with an `rpd` link; the result is in the pull request |
| A consumer of `POST /organisations` relies on `gb-eng` being refused | Low | The change only accepts more; a request that was valid before is stored and returned as before |
| A later story adds a second service and must change two check constraints | Low | The `WasteServiceCodes` summary names both, and one changeset can change both |
| A scheme stored with a mistake cannot be corrected or removed through the API | Low | Updating a scheme is its own story; the story's purpose is test data ahead of the migration |

## Notes

- Branches: `MAV-133-add-a-compliance-scheme-spec` for this spec, then `MAV-133-add-a-compliance-scheme-slice-1` to `-slice-5`, each from `main`.
- The delivered specs named here are not edited.
- "How to test" for slice 4: apply the changelog, then with write credentials and `version=2` create an organisation and send `POST /compliance-schemes` with its id, a name, `rpd` and `GB-ENG`. Expect `201`, the five members and the `Location` header, and one row in `compliance_scheme`. Send an unknown operator id and expect `400` under `complianceScheme.operatorOrganisationId`; send `dwt` as the service and expect `400` under `complianceScheme.service`. For slice 5: send the first request again, also with the name in another case, and expect `409` with `complianceSchemeId`; send it with `GB-SCT` and expect `201`.
- The story's Context still has lines from before the review call ("if it is approved", "both able to act as operators", the "Versioning" line, and "the page has no create-scheme section yet"). Its scenarios and answered open questions are what this spec follows. Updating the story is the author's.
- The Confluence "Add Compliance Scheme" section has no response body yet, and its "Get Compliance Scheme" response has no `service` or `regulatorNation`; MAV-68 needs both.
- The Miro board is named by title and not linked: this repository is public.
- Ids and names in the examples are synthetic.
