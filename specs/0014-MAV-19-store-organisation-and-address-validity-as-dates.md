# MAV-19: Store organisation and address validity as dates

| | |
|---|---|
| Type | Improvement: `valid_from` and `valid_to` of `organisation` and `organisation_address` become calendar dates (`date`, `DateOnly`), as on `subsidiary`. The v2 create endpoint sets `valid_from` to the date in London from `ILondonClock` before the organisation reaches the database, and `TimestampInterceptor` sets only the audit timestamps. The v2 create response gives `validFrom` and `validTo` as `YYYY-MM-DD`, and `GET /organisations/{id}` and `GET /organisations/{id}/subsidiaries/{service}` give `validTo` that way. `created_at` and `updated_at` stay UTC instants; every v1 endpoint is unchanged |
| Priority | P2 (Medium): it changes the v2 contract, so it should land before any service consumes v2; nothing is blocked by it today |
| Parent | MAV-10 Access to org data via Org API |
| Risk | Low (see Risks) |
| Source | Team discussion of date handling, 8 December 2026 (agreed to treat validity as a date, not a UTC instant); the author's answers of 9 December 2026, recorded in Decisions; review of #323, 9 December 2026 (where the date is set; time zone data for the conversion); spec 0012 (the London date, delivered in #317) |

## Problem/Opportunity

The repo holds validity in two ways. A subsidiary link's `valid_from` and `valid_to` are dates (`date` in changelog 1.6, `DateOnly` on `Subsidiary`), and spec 0012 reads them against `ILondonClock.Today`. An organisation's and an address link's are UTC instants (`timestamptz` in changelog 1.1, `DateTime` on `Organisation` and `OrganisationAddress`), turned back into `DateTimeOffset` for the v2 responses by two `AsUtc` helpers.

The team agreed on 8 December 2026 that validity is a business date and that the instant something was stored is audit, kept in `created_at` and `updated_at`. With two representations, every comparison across them needs a conversion, and each conversion is a choice of time zone that nobody wrote down. One rule removes them: validity is a `DateOnly`, audit is a UTC timestamp, and the only conversion is `ILondonClock.Today`.

What is already in place:

- `changelog/db.changelog-1.1.xml`: `organisation.valid_from` (not null) and `valid_to`, `organisation_address.valid_from` (not null) and `valid_to`, all `timestamptz`; `ck_organisation_valid_to` and `ck_organisation_address_valid_to` require `valid_to IS NULL OR valid_to > valid_from`; `ux_organisation_address_current` on `(organisation_id, usage_type_id) WHERE valid_to IS NULL`.
- `Organisation` and `OrganisationAddress` (`src/Api/Data/Postgres/Entities`) implement `IValidFrom`, whose `ValidFrom` is a `DateTime`. `TimestampInterceptor` sets it on insert, when unset, to `TimeProvider.GetUtcNowWithoutMicroseconds()`, the same instant as `CreatedAt` and `UpdatedAt`.
- `PostgresOrganisationService` resets `ValidFrom` to `default` before its retry after a `ux_address_values` violation, so the retried save sets it afresh.
- Nothing sets `valid_to` on either table.
- `OrganisationResponse` (the create's item) has `DateTimeOffset ValidFrom` and `DateTimeOffset? ValidTo`; `OrganisationDetailsResponse` (`GET /organisations/{id}` and the items of `GET /organisations/{id}/subsidiaries/{service}`) has `DateTimeOffset? ValidTo`. `CreateOrganisationExtensions` and `OrganisationDetailsExtensions` fill them through `AsUtc`.
- `ILondonClock` and `LondonClock` (`src/Api/Utils/LondonClock.cs`, spec 0012) give `DateOnly Today` in `Europe/London`. `Program.cs` registers it and resolves it at start-up; the production image has `tzdata`.
- v1 does not read these tables or fields.

Who benefits: the team, which reasons about one kind of validity; and Manage Account, Meet Obligations and the calculators, which get validity in the same `YYYY-MM-DD` form as `joinerDate`.

## Proposed Solution

### Schema

A new `changelog/db.changelog-1.7.xml`, included at the end of `db.changelog.xml`, with these changesets in this order:

1. Drop `ck_organisation_valid_to` and `ck_organisation_address_valid_to`. Rollback: add both again as in changelog 1.1, `valid_to IS NULL OR valid_to > valid_from`; it runs last, once the columns are `timestamptz` again.
2. Change `organisation.valid_from` and `valid_to` to `date`, converting each value to its date in London: `USING (valid_from AT TIME ZONE 'Europe/London')::date`, and the same for `valid_to`. Rollback: back to `timestamptz` as midnight in London, `USING (valid_from::timestamp AT TIME ZONE 'Europe/London')`.
3. The same for `organisation_address`.
4. Add both checks again as `valid_to IS NULL OR valid_to >= valid_from`, as `ck_subsidiary_valid_to` does. Rollback: drop both; changeset 1's rollback adds the `>` checks again.
5. Tag `v1.7.0`.

The time zone is named in each expression, so the database session's own time zone never decides a date. The expressions run inside Postgres, which resolves `Europe/London` from its own time zone data: Liquibase only sends the SQL, so its container needs none. The Compose image `postgres:16-alpine` has the zone (checked on 9 December 2026: 23:30 UTC on 30 June 2026 gives 2026-07-01); in CDP, RDS manages its own. A missing zone would fail the changeset with an error, never store a wrong date. `ux_organisation_address_current` and the `NOT NULL` on `valid_from` are unchanged.

A row with `valid_from = valid_to` covers no date, as on `subsidiary` (spec 0013, "Periods and overlap"). Nothing writes one yet: it becomes possible once a later story ends an address link on the day it started.

### Entities, the endpoint and the interceptor

The validity date is decided above the database layer, as a subsidiary's joiner date already is (spec 0010), so persistence only stores it.

- `Organisation` and `OrganisationAddress` get `required DateOnly ValidFrom` and `DateOnly? ValidTo`. With `required`, code that builds either entity without a `ValidFrom` does not compile, so a forgotten date can never be stored as `0001-01-01`. Their configurations keep the column names; Npgsql maps `DateOnly` to `date`. `IValidFrom` is deleted.
- The v2 create endpoint (`src/Api/Endpoints/Organisations/Post.cs`) takes `ILondonClock` from the services, reads `Today` once for the request, and passes it to `ToEntity(organisationTypeId, usageTypeIds, validFrom)` (`CreateOrganisationExtensions`), which sets it as the `ValidFrom` of the organisation and of every `OrganisationAddress` link.
- `TimestampInterceptor` sets only `CreatedAt` and `UpdatedAt`, as now from `GetUtcNowWithoutMicroseconds()`. Its branch for `IValidFrom` and `SetIfUnset` are deleted, and its summary says that `valid_from` is a business date the caller sets (this spec).
- `ILondonClock` stays registered in `Program.cs` (spec 0012); `AddPostgres` does not change.
- `PostgresOrganisationService` no longer resets `ValidFrom` before its retry after a `ux_address_values` violation: the date comes with the request, so the retried save stores the same date. The reset and its comment are deleted.

### API contract

| Response | Member | Before | After |
|---|---|---|---|
| `201` of v2 `POST /organisations` (`OrganisationResponse`) | `validFrom` | `"2026-11-02T10:15:30.123+00:00"` | `"2026-11-02"` |
| | `validTo` | date-time, omitted when null | `YYYY-MM-DD`, omitted when null |
| v2 `GET /organisations/{id}` and the items of v2 `GET /organisations/{id}/subsidiaries/{service}` (`OrganisationDetailsResponse`) | `validTo` | date-time, omitted when null | `YYYY-MM-DD`, omitted when null |

`OrganisationResponse.ValidFrom` becomes `required DateOnly`, and both `ValidTo` members `DateOnly?`. The mappings copy the values. The private `AsUtc` helper of `OrganisationDetailsExtensions` is deleted; the one of `CreateOrganisationExtensions` stays, for `createdAt` and `updatedAt` only (Decisions, "`AsUtc`"). `createdAt` and `updatedAt` are unchanged.

The `<summary>` of each of these three members ends "ISO 8601 extended format with offset", and the OpenAPI document gives it as the member's `description`. That sentence becomes "A calendar date in the form `YYYY-MM-DD`.", and "When" becomes "The date": `OrganisationResponse.ValidFrom` reads "The date this version of the organisation became valid. A calendar date in the form `YYYY-MM-DD`.", and both `ValidTo` members read "The date this version of the organisation stopped being valid; absent while it is current. A calendar date in the form `YYYY-MM-DD`."

### OpenAPI

`/openapi/v2.json`: `validFrom` and `validTo` of `OrganisationResponse`, and `validTo` of `OrganisationDetailsResponse`, change from `format: date-time` to `format: date`, as `joinerDate` already is, and their `description` becomes the summary given in "API contract". `OpenApiTests.OpenApiV2_VerifyAsExpected` is re-verified after its diff is read and shows only those `format` and `description` changes. `/openapi/v1.json` does not change.

### Code layout

| Path | Change |
|---|---|
| `changelog/db.changelog-1.7.xml`, `changelog/db.changelog.xml` | New: the changesets of "Schema"; included last |
| `tests/Api.IntegrationTests/Scenarios/DatabaseChangelogTests.cs` | The `v1.7.0` tag |
| `src/Api/Data/Postgres/Entities/Organisation.cs`, `OrganisationAddress.cs` | `required DateOnly ValidFrom`, `DateOnly? ValidTo` |
| `src/Api/Data/Postgres/Entities/IValidFrom.cs` | Deleted |
| `src/Api/Data/Postgres/TimestampInterceptor.cs` | Audit timestamps only: the `IValidFrom` branch and `SetIfUnset` removed |
| `src/Api/Endpoints/Organisations/Post.cs` | `ILondonClock` from the services; `Today` passed to `ToEntity` |
| `src/Api/Services/PostgresOrganisationService.cs` | The `ValidFrom` reset before the retry removed |
| `src/Api/Dtos/OrganisationResponse.cs`, `OrganisationDetailsResponse.cs` | `DateOnly` members and their summaries |
| `src/Api/Mapping/CreateOrganisationExtensions.cs` | `ToEntity` takes `validFrom` and sets it on the organisation and every link; `AsUtc` no longer used for validity |
| `src/Api/Mapping/OrganisationDetailsExtensions.cs` | `AsUtc` removed |
| `README.md` | A paragraph for `db.changelog-1.7.xml` in "Postgres schema changes", after the one for 1.6 |

No route, request DTO, validator, service registration, NuGet package, Mongo or v1 code changes. `README.md` gains only the changelog 1.7 paragraph, as each changelog from 1.3 has one; it describes no v2 response, so nothing else in it changes.

### Tests

`*.verified.*` snapshots are frozen artefacts. Three change on purpose, each re-verified after its diff is read: `OpenApiTests.OpenApiV2_VerifyAsExpected`, `PostTests.WhenValidRequest_ShouldCreate` and `CreateOrganisationTests.FullPayload_ShouldCreateOrganisationAndRows`, whose `validFrom` becomes a date. Test data is synthetic. A test that compares a stored date with today in London reads `ILondonClock.Today` before and after the request and accepts either, so a run across midnight does not fail.

| Project | Test |
|---|---|
| `Api.Tests` (`Mapping/CreateOrganisationExtensionsTests.cs`) | The full set of cases of where the date goes: `ToEntity` sets the `validFrom` it is given on the organisation and on every link, for one address, for several, and for one address with two kinds; `ToResponse` copies `validFrom` and `validTo` as dates, and a null `validTo` stays null |
| `Api.Tests` (`Mapping/OrganisationDetailsExtensionsTests.cs`) | `validTo` is copied as a date; a null `validTo` stays null |
| `Api.Tests` (`Endpoints/Organisations/PostTests.cs`, with a substitute `ILondonClock`) | The wiring: with `Today` 2026-07-01, the organisation passed to `CreateAsync` and each of its links have `ValidFrom` 2026-07-01, and the `201` snapshot carries `validFrom` as that date. The London date itself, including the days the clocks change, is `LondonClockTests` of spec 0012, so this spec adds no case for it |
| `Api.Tests` (`Data/TimestampInterceptorTests.cs`) | The interceptor leaves `ValidFrom` as the entity carries it: `WhenAdded_ShouldOverwriteAuditTimestampsButKeepValidFrom` keeps its expectations; the other cases keep theirs, with `ValidFrom` set where an entity is built |
| `Api.Tests` (`Endpoints/OpenApi/OpenApiTests.cs`) | The v2 snapshot shows `format: date`; the v1 snapshot is unchanged |
| `Api.Tests` (`Data/PostgresDbContextModelTests.cs`) | `Organisation` and `OrganisationAddress` map `ValidFrom` and `ValidTo` as `date`, as `Subsidiary_ShouldMapValidFromAndValidToAsDates` does |
| `Api.IntegrationTests` (`Scenarios/OrganisationSchemaTests.cs`) | Against Postgres, for each table: the two columns are `date`; a row with `valid_to = valid_from` is stored; a row with `valid_to` before `valid_from` is refused by its check |
| `Api.IntegrationTests` (`Scenarios/CreateOrganisationTests.cs`) | One case for the wiring: a created organisation and each of its `organisation_address` rows have `valid_from` equal to today in London and no `valid_to`; the `201` body's `validFrom` is the same date. The snapshot is re-verified |
| `Api.IntegrationTests` (`Scenarios/DatabaseChangelogTests.cs`) | `DatabaseChangelog_ShouldHoldTag` gains `[InlineData("v1.7.0")]`, and its comment a line for 1.7: validity of `organisation` and `organisation_address` as dates |
| Existing tests whose assertions change | Each assertion below rested on validity being the same instant as `created_at`, on the interceptor setting `valid_from`, or on the `>` check, and changes as stated. Every test that builds an `Organisation` or `OrganisationAddress` sets `ValidFrom`, which `required` asks for. `Api.Tests` `Services/PostgresOrganisationServiceTests.cs`: `CreateAsync_WhenRetrying_ShouldUnsetValidFromSoTheThreeTimestampsMatchAgain` becomes a case that the retried save keeps the `ValidFrom` of the organisation and its links, and its fake context no longer records or stamps `IValidFrom`. `Api.IntegrationTests` `Services/PostgresOrganisationServiceTests.cs`, the retry: instead of `CreatedAt` and `UpdatedAt` equal to `ValidFrom`, the organisation's and its link's `ValidFrom` are the date the test gave. `Scenarios/CreateOrganisationTests.cs`: instead of `createdAt` and `updatedAt` equal to `validFrom` and `validFrom` after the request's start, `validFrom` is today in London; the stored `valid_from` equals the response's date, not its `UtcDateTime`. `Scenarios/GetOrganisationDetailsTests.cs`: `OrganisationWithValidTo_ShouldStillBeReturned` compares `validTo` as a date and drops its offset check; `End()` sets `valid_to` to the link's `valid_from`, which the `>=` check allows, and its comment says so. `Scenarios/OrganisationSchemaTests.cs`: the `DateTimeKind.Utc` checks are dropped, and the ended link's `valid_to` is a date no earlier than its `valid_from` |
| `Api.IntegrationTests` (other existing tests) | Pass with only the date types changed where they build or read these rows |
| `Api.V1.Tests` | No test or snapshot changes; every test passes as it is |

### Work breakdown

One pull request: the changeset, the entities, the endpoint, the interceptor and the response types must change together for the API to build and the gate to pass, and the author reviews them as one decision (9 December 2026). Splitting off the contract would mean a pull request that stores dates but returns date-times, which nobody wants. Criterion 8 holds for the slice as a whole.

| Slice | Work | Criteria | Size | Verified by |
|---|---|---|---|---|
| 1 | "Schema", "Entities, the endpoint and the interceptor", "API contract" and "OpenAPI": changelog 1.7, the `DateOnly` members of the two entities and two response DTOs, `ILondonClock.Today` passed from the create endpoint through `ToEntity`, the interceptor reduced to audit timestamps, `IValidFrom` and the retry's reset deleted, `AsUtc` removed from the validity members, and the three re-verified snapshots | 1 to 8 | `well within the guide` | Where the date goes, full cases: unit, `CreateOrganisationExtensionsTests` in `Api.Tests`; the wiring from the clock: `PostTests` in `Api.Tests`; the interceptor leaving it alone: `TimestampInterceptorTests` in `Api.Tests`. The response mappings and the contract: unit, the mapping tests, `PostTests` and `OpenApiTests` in `Api.Tests`. The wiring and the stored dates: one case in `CreateOrganisationTests` in `Api.IntegrationTests`. The column types and checks need the real database: `OrganisationSchemaTests` in `Api.IntegrationTests`. `Api.V1.Tests` unchanged; the full gate |

## Acceptance Criteria

- [ ] 1. `organisation.valid_from`, `organisation.valid_to`, `organisation_address.valid_from` and `organisation_address.valid_to` are `date` columns after changelog 1.7 is applied, and the entities map them as `DateOnly`.
- [ ] 2. On each of the two tables, a row with `valid_to` equal to `valid_from` is stored, and a row with `valid_to` before `valid_from` is refused by the table's check.
- [ ] 3. v2 `POST /organisations` stores `valid_from` equal to `ILondonClock.Today`, read once for the request, on the new organisation and on each of its `organisation_address` rows: with `Today` 2026-07-01, every one of them gets 2026-07-01; `created_at` and `updated_at` stay the UTC instant of the save.
- [ ] 4. `TimestampInterceptor` never sets or changes `valid_from`: an entity is stored with the `ValidFrom` it carries, the retry after a `ux_address_values` violation stores the same date as the first attempt, and an update changes neither `valid_from` nor `created_at`.
- [ ] 5. The `201` of v2 `POST /organisations` gives `validFrom` as `YYYY-MM-DD`, the date stored for the organisation, and no `validTo` when it is null; the request still cannot set either.
- [ ] 6. v2 `GET /organisations/{id}` and the items of v2 `GET /organisations/{id}/subsidiaries/{service}` give `validTo` as `YYYY-MM-DD` when it is set and omit it when it is null.
- [ ] 7. `/openapi/v2.json` shows `format: date` for `validFrom` and `validTo` of `OrganisationResponse` and for `validTo` of `OrganisationDetailsResponse`, each described as a calendar date in the form `YYYY-MM-DD`, with no other change.
- [ ] 8. Every other behaviour is unchanged: the existing tests pass, changed only in their date types and in the assertions listed in Tests, "Existing tests whose assertions change", including the retry after a `ux_address_values` violation; `/openapi/v1.json` is unchanged; `Api.V1.Tests` passes with no test or snapshot changed; no published changeset is edited; no NuGet package is added; the full gate passes.

## Out of Scope

- Ending an address link or an organisation (setting `valid_to`), and how two address links of one kind on the same day are ordered: the story that first writes `valid_to` on these tables decides that.
- A client-settable `validFrom` on create (spec 0005, Out of Scope).
- Returning an address link's dates, or the organisation's `validFrom` from `GET /organisations/{id}` (spec 0006, Decisions, "Address dates" and "Organisation dates").
- `created_at` and `updated_at` on any table, and every Mongo and v1 date.
- An automated test of the data conversion in changelog 1.7: see Decisions, "Existing data".

## Decisions

| Topic | Decision |
|---|---|
| Validity is a date | `valid_from` and `valid_to` of `organisation` and `organisation_address` are calendar dates, as on `subsidiary`; the instant a row was stored or changed is `created_at` and `updated_at` (team discussion, 8 December 2026; author, 9 December 2026). This supersedes, for these two columns of both tables, spec 0003's "Where a table has `valid_from` and `valid_to`: `valid_from` is `timestamptz`" (changelog 1.1), and spec 0005's "`validFrom`, `createdAt` and `updatedAt` come from `TimestampInterceptor`, so on create all three are the same instant": `validFrom` is now the date in London of the request |
| Where the date is set | The create endpoint reads `ILondonClock.Today` and the mapping puts it on the entities; `TimestampInterceptor` sets audit timestamps only, and `IValidFrom` is deleted (review of #323, 9 December 2026, accepted by the author that day). The date is a business decision, made before the data reaches the store and whatever the store is, as a subsidiary's joiner date already is (spec 0010). This supersedes spec 0003's "`valid_from` … set by `TimestampInterceptor` when the caller leaves it unset", and an earlier draft of this spec, in which the interceptor took `ILondonClock` and `AddPostgres` registered it; the draft was not merged, so it was edited in place |
| Today | The date is `ILondonClock.Today`, the one definition of "today" (spec 0012, Decisions, "Today"), never the UTC date of `TimeProvider` |
| Required date | `ValidFrom` is a `required` member of both entities, so no code path can leave it unset and store `0001-01-01`. The interceptor's "set when unset" did that job before; without it, the compiler does |
| Wire format | v2 gives these members as `YYYY-MM-DD`, like `joinerDate` (author, 9 December 2026). It changes the v2 contract of specs 0005 and 0006; no service consumes v2 yet (spec 0013, Decisions, "Circle check removed"), so no caller breaks |
| Existing data | Each stored instant becomes its date in London, the date `ILondonClock.Today` would have given when the row was stored (author, 9 December 2026). Only test environments hold Postgres organisations (author, 9 December 2026), so the conversion is done in place by the changeset and checked by hand on the local stack (Notes), not by an automated test |
| Checks | `ck_organisation_valid_to` and `ck_organisation_address_valid_to` become `valid_to >= valid_from`, as `ck_subsidiary_valid_to` (author, 9 December 2026). This supersedes spec 0003's check `valid_to IS NULL OR valid_to > valid_from` for these tables. With dates, a link that starts and ends on one day has equal dates, which `>` would refuse |
| Snapshots | `OpenApiTests.OpenApiV2_VerifyAsExpected`, `PostTests.WhenValidRequest_ShouldCreate` and `CreateOrganisationTests.FullPayload_ShouldCreateOrganisationAndRows` change on purpose because the contract changes; each is re-verified after its diff is read. No v1 snapshot changes |
| `AsUtc` | `CreateOrganisationExtensions` keeps its private `AsUtc` helper, used only for `createdAt` and `updatedAt`; only the helper of `OrganisationDetailsExtensions`, which has no other use, is deleted. Assumption made while planning slice 1 (9 December 2026): an earlier wording deleted both, but `createdAt` and `updatedAt` are unchanged by this spec and still need the conversion that treats an unspecified kind as UTC, which `ToResponse_WithAnUnspecifiedKind_ShouldTreatTheTimestampAsUtc` pins |
| Story | MAV-19 (author, 9 December 2026): its read of spec 0012 compares subsidiary dates with `ILondonClock.Today`, and this makes the organisations it returns use the same kind of validity |
| Spec number | 0014, the next after 0013 |
| One slice | One pull request (author, 9 December 2026) |

## Open Questions

None. The author answered the contract, conversion, check, live-data, slicing and priority questions on 9 December 2026 (Decisions).

## Dependencies

- Spec 0012, slice 3, delivered in #317: `ILondonClock` and `tzdata` in the production image. The branch for this spec starts from a `main` that has it.
- The story that first sets `valid_to` on `organisation` or `organisation_address` relies on the relaxed checks of this spec.

## Risks

| Risk | Level | Mitigation |
|---|---|---|
| A v2 client built against the date-time format breaks | Low | No service consumes v2 yet; the OpenAPI document states the new format |
| The conversion gives a row the wrong date | Low | The time zone is named in each `USING` expression, so the session time zone plays no part; Postgres, not the Liquibase container, resolves the zone, and a missing zone fails the changeset ("Schema"); only test environments hold data; checked by hand on the local stack before review (Notes) |
| EF Core does not accept a `required` member on an entity it builds from a query | Low | EF Core sets properties after construction and does not check `required`, which is a compile-time rule for object initialisers; the slice confirms it with the existing reads. If it fails, the slice stops and asks rather than dropping `required` |
| Two address links of one kind on the same day cannot be ordered by `valid_from` alone | Low | Nothing writes such links yet; the story that ends address links orders them, for example by `created_at` (Out of Scope) |
| An organisation created just after midnight in London during British Summer Time gets a date one day after the UTC date | Low | Intended: "today" is the date in London (spec 0012); `created_at` keeps the instant |

## Notes

- Branches: `MAV-19-store-organisation-and-address-validity-as-dates-spec` for this spec, then `MAV-19-store-organisation-and-address-validity-as-dates-slice-1`, both from `main`.
- Checking the conversion by hand, for "How to test": with the stack on `main`, create an organisation through v2 `POST /organisations`; apply changelog 1.7; the organisation's and its address links' `valid_from` read as the London date of their former instant, and `created_at` is unchanged.
- Specs 0003, 0005 and 0006 are delivered and are not edited; this spec records what it changes in Decisions.
- Dates in the examples are synthetic.
