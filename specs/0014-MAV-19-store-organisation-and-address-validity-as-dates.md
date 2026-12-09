# MAV-19: Store organisation and address validity as dates

| | |
|---|---|
| Type | Improvement: `valid_from` and `valid_to` of `organisation` and `organisation_address` become calendar dates (`date`, `DateOnly`), as on `subsidiary`, and `TimestampInterceptor` sets `valid_from` to the date in London from `ILondonClock`. The v2 create response gives `validFrom` and `validTo` as `YYYY-MM-DD`, and `GET /organisations/{id}` and `GET /organisations/{id}/subsidiaries/{service}` give `validTo` that way. `created_at` and `updated_at` stay UTC instants; every v1 endpoint is unchanged |
| Priority | P2 (Medium): it changes the v2 contract, so it should land before any service consumes v2; nothing is blocked by it today |
| Parent | MAV-10 Access to org data via Org API |
| Risk | Low (see Risks) |
| Source | Team discussion of date handling, 8 December 2026 (agreed to treat validity as a date, not a UTC instant); the author's answers of 9 December 2026, recorded in Decisions; spec 0012 (the London date, delivered in #317) |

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

The time zone is named in each expression, so the database session's own time zone never decides a date. `ux_organisation_address_current` and the `NOT NULL` on `valid_from` are unchanged.

A row with `valid_from = valid_to` covers no date, as on `subsidiary` (spec 0013, "Periods and overlap"). Nothing writes one yet: it becomes possible once a later story ends an address link on the day it started.

### Entities and the interceptor

- `IValidFrom.ValidFrom` becomes `DateOnly`; `Organisation` and `OrganisationAddress` get `DateOnly ValidFrom` and `DateOnly? ValidTo`. Their configurations keep the column names; Npgsql maps `DateOnly` to `date`.
- `TimestampInterceptor` takes `ILondonClock` as well as `TimeProvider`. On insert it sets an unset `ValidFrom` (`default(DateOnly)`) to `ILondonClock.Today`, read once per save. `CreatedAt` and `UpdatedAt` stay `GetUtcNowWithoutMicroseconds()`. Its summary says that validity is the date in London and audit the UTC instant (this spec).
- `AddPostgres` registers `ILondonClock` with `TryAddSingleton<ILondonClock, LondonClock>()`, beside `TimeProvider`, so a bare service collection, as in the integration tests, can build the interceptor. It is registered once: the `AddSingleton<ILondonClock, LondonClock>()` in `Program.cs` is removed, since it would add a second registration, and the start-up resolve of spec 0012 stays.
- `PostgresOrganisationService` keeps its reset to `default` before the retry; its comment says that the retried save sets the date again, not that three instants match.

### API contract

| Response | Member | Before | After |
|---|---|---|---|
| `201` of v2 `POST /organisations` (`OrganisationResponse`) | `validFrom` | `"2026-11-02T10:15:30.123+00:00"` | `"2026-11-02"` |
| | `validTo` | date-time, omitted when null | `YYYY-MM-DD`, omitted when null |
| v2 `GET /organisations/{id}` and the items of v2 `GET /organisations/{id}/subsidiaries/{service}` (`OrganisationDetailsResponse`) | `validTo` | date-time, omitted when null | `YYYY-MM-DD`, omitted when null |

`OrganisationResponse.ValidFrom` becomes `required DateOnly`, and both `ValidTo` members `DateOnly?`. The two private `AsUtc` helpers are deleted and the mappings copy the values. `createdAt` and `updatedAt` are unchanged.

The `<summary>` of each of these three members ends "ISO 8601 extended format with offset", and the OpenAPI document gives it as the member's `description`. That sentence becomes "A calendar date in the form `YYYY-MM-DD`.", and "When" becomes "The date": `OrganisationResponse.ValidFrom` reads "The date this version of the organisation became valid. A calendar date in the form `YYYY-MM-DD`.", and both `ValidTo` members read "The date this version of the organisation stopped being valid; absent while it is current. A calendar date in the form `YYYY-MM-DD`."

### OpenAPI

`/openapi/v2.json`: `validFrom` and `validTo` of `OrganisationResponse`, and `validTo` of `OrganisationDetailsResponse`, change from `format: date-time` to `format: date`, as `joinerDate` already is, and their `description` becomes the summary given in "API contract". `OpenApiTests.OpenApiV2_VerifyAsExpected` is re-verified after its diff is read and shows only those `format` and `description` changes. `/openapi/v1.json` does not change.

### Code layout

| Path | Change |
|---|---|
| `changelog/db.changelog-1.7.xml`, `changelog/db.changelog.xml` | New: the changesets of "Schema"; included last |
| `tests/Api.IntegrationTests/Scenarios/DatabaseChangelogTests.cs` | The `v1.7.0` tag |
| `src/Api/Data/Postgres/Entities/IValidFrom.cs`, `Organisation.cs`, `OrganisationAddress.cs` | `DateOnly ValidFrom`, `DateOnly? ValidTo` |
| `src/Api/Data/Postgres/TimestampInterceptor.cs` | `ILondonClock`; `ValidFrom` from `Today` |
| `src/Api/Data/PostgresServiceCollectionExtensions.cs`, `src/Api/Program.cs` | `ILondonClock` registered once, in `AddPostgres` |
| `src/Api/Services/PostgresOrganisationService.cs` | The retry comment |
| `src/Api/Dtos/OrganisationResponse.cs`, `OrganisationDetailsResponse.cs` | `DateOnly` members and their summaries |
| `src/Api/Mapping/CreateOrganisationExtensions.cs`, `OrganisationDetailsExtensions.cs` | `AsUtc` removed |

No endpoint, request DTO, validator, NuGet package, Mongo or v1 code changes. `README.md` does not change: it describes no v2 response.

### Tests

`*.verified.*` snapshots are frozen artefacts. Three change on purpose, each re-verified after its diff is read: `OpenApiTests.OpenApiV2_VerifyAsExpected`, `PostTests.WhenValidRequest_ShouldCreate` and `CreateOrganisationTests.FullPayload_ShouldCreateOrganisationAndRows`, whose `validFrom` becomes a date. Test data is synthetic. A test that compares a stored date with today in London reads `ILondonClock.Today` before and after the request and accepts either, so a run across midnight does not fail.

| Project | Test |
|---|---|
| `Api.Tests` (`Data/TimestampInterceptorTests.cs`, with `FakeTimeProvider` behind a `LondonClock`) | The full set of cases of the date rule. An insert at 23:30 UTC on 30 June 2026 gets `ValidFrom` 2026-07-01 and `CreatedAt` 2026-06-30T23:30Z; at 23:30 UTC on 15 January 2026, `ValidFrom` 2026-01-15. A `ValidFrom` already set is kept. An update changes neither `ValidFrom` nor `CreatedAt`. The existing cases for `CreatedAt` and `UpdatedAt` keep their expectations |
| `Api.Tests` (`Mapping/CreateOrganisationExtensionsTests.cs`, `Mapping/OrganisationDetailsExtensionsTests.cs`) | `validFrom` and `validTo` are copied as dates; a null `validTo` stays null |
| `Api.Tests` (`Endpoints/Organisations/PostTests.cs`, `Endpoints/OpenApi/OpenApiTests.cs`) | The `201` snapshot carries `validFrom` as a date; the v2 snapshot shows `format: date`; the v1 snapshot is unchanged |
| `Api.Tests` (`Data/PostgresDbContextModelTests.cs`) | `Organisation` and `OrganisationAddress` map `ValidFrom` and `ValidTo` as `date`, as `Subsidiary_ShouldMapValidFromAndValidToAsDates` does |
| `Api.IntegrationTests` (`Scenarios/OrganisationSchemaTests.cs`) | Against Postgres, for each table: the two columns are `date`; a row with `valid_to = valid_from` is stored; a row with `valid_to` before `valid_from` is refused by its check |
| `Api.IntegrationTests` (`Scenarios/CreateOrganisationTests.cs`) | One case for the wiring: a created organisation and each of its `organisation_address` rows have `valid_from` equal to today in London and no `valid_to`; the `201` body's `validFrom` is the same date. The snapshot is re-verified |
| `Api.IntegrationTests` (`Scenarios/DatabaseChangelogTests.cs`) | `DatabaseChangelog_ShouldHoldTag` gains `[InlineData("v1.7.0")]`, and its comment a line for 1.7: validity of `organisation` and `organisation_address` as dates |
| Existing tests whose assertions change | Each assertion below rested on validity being the same instant as `created_at`, or on the `>` check, and changes as stated. `Api.Tests` `Services/PostgresOrganisationServiceTests.cs`: `CreateAsync_WhenRetrying_ShouldUnsetValidFromSoTheThreeTimestampsMatchAgain` is renamed for the retried save setting the date again, and its fake context records and stamps `DateOnly` values. `Api.IntegrationTests` `Services/PostgresOrganisationServiceTests.cs`, the retry: instead of `CreatedAt` and `UpdatedAt` equal to `ValidFrom`, the organisation's `ValidFrom` is today in London and its link's `ValidFrom` equals it. `Scenarios/CreateOrganisationTests.cs`: instead of `createdAt` and `updatedAt` equal to `validFrom` and `validFrom` after the request's start, `validFrom` is today in London; the stored `valid_from` equals the response's date, not its `UtcDateTime`. `Scenarios/GetOrganisationDetailsTests.cs`: `OrganisationWithValidTo_ShouldStillBeReturned` compares `validTo` as a date and drops its offset check; `End()` sets `valid_to` to the link's `valid_from`, which the `>=` check allows, and its comment says so. `Scenarios/OrganisationSchemaTests.cs`: the `DateTimeKind.Utc` checks are dropped, and the ended link's `valid_to` is a date no earlier than its `valid_from` |
| `Api.IntegrationTests` (other existing tests) | Pass with only the date types changed where they build or read these rows |
| `Api.V1.Tests` | No test or snapshot changes; every test passes as it is |

### Work breakdown

One pull request: the changeset, the entities, the interceptor and the response types must change together for the API to build and the gate to pass, and the author reviews them as one decision (9 December 2026). Splitting off the contract would mean a pull request that stores dates but returns date-times, which nobody wants. Criterion 8 holds for the slice as a whole.

| Slice | Work | Criteria | Size | Verified by |
|---|---|---|---|---|
| 1 | "Schema", "Entities and the interceptor", "API contract" and "OpenAPI": changelog 1.7, the `DateOnly` members of the two entities and two response DTOs, `TimestampInterceptor` on `ILondonClock`, its registration in `AddPostgres`, the removal of `AsUtc`, and the three re-verified snapshots | 1 to 8 | `well within the guide` | The date rule's full cases: unit, `TimestampInterceptorTests` in `Api.Tests`. The mappings and the contract: unit, the mapping tests, `PostTests` and `OpenApiTests` in `Api.Tests`. The wiring and the stored dates: one case in `CreateOrganisationTests` in `Api.IntegrationTests`. The column types and checks need the real database: `OrganisationSchemaTests` in `Api.IntegrationTests`. `Api.V1.Tests` unchanged; the full gate |

## Acceptance Criteria

- [ ] 1. `organisation.valid_from`, `organisation.valid_to`, `organisation_address.valid_from` and `organisation_address.valid_to` are `date` columns after changelog 1.7 is applied, and the entities map them as `DateOnly`.
- [ ] 2. On each of the two tables, a row with `valid_to` equal to `valid_from` is stored, and a row with `valid_to` before `valid_from` is refused by the table's check.
- [ ] 3. A new organisation and each of its `organisation_address` rows get `valid_from` equal to `ILondonClock.Today` at the save: an insert at 23:30 UTC on 30 June 2026 stores 2026-07-01, and one at 23:30 UTC on 15 January 2026 stores 2026-01-15; `created_at` and `updated_at` stay the UTC instant of the save.
- [ ] 4. A `ValidFrom` already set on an entity is kept on insert, and an update changes neither `valid_from` nor `created_at`.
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
| Validity is a date | `valid_from` and `valid_to` of `organisation` and `organisation_address` are calendar dates, as on `subsidiary`; the instant a row was stored or changed is `created_at` and `updated_at` (team discussion, 8 December 2026; author, 9 December 2026). This supersedes, for these two columns of both tables, spec 0003's "Where a table has `valid_from` and `valid_to`: `valid_from` is `timestamptz`" (changelog 1.1), and spec 0005's "`validFrom`, `createdAt` and `updatedAt` come from `TimestampInterceptor`, so on create all three are the same instant": `validFrom` is now the date of that instant in London |
| Today | `TimestampInterceptor` takes the date from `ILondonClock.Today`, the one definition of "today" (spec 0012, Decisions, "Today"), never from the UTC date of `TimeProvider` |
| Wire format | v2 gives these members as `YYYY-MM-DD`, like `joinerDate` (author, 9 December 2026). It changes the v2 contract of specs 0005 and 0006; no service consumes v2 yet (spec 0013, Decisions, "Circle check removed"), so no caller breaks |
| Existing data | Each stored instant becomes its date in London, the date `ILondonClock.Today` would have given when the row was stored (author, 9 December 2026). Only test environments hold Postgres organisations (author, 9 December 2026), so the conversion is done in place by the changeset and checked by hand on the local stack (Notes), not by an automated test |
| Checks | `ck_organisation_valid_to` and `ck_organisation_address_valid_to` become `valid_to >= valid_from`, as `ck_subsidiary_valid_to` (author, 9 December 2026). This supersedes spec 0003's check `valid_to IS NULL OR valid_to > valid_from` for these tables. With dates, a link that starts and ends on one day has equal dates, which `>` would refuse |
| Snapshots | `OpenApiTests.OpenApiV2_VerifyAsExpected`, `PostTests.WhenValidRequest_ShouldCreate` and `CreateOrganisationTests.FullPayload_ShouldCreateOrganisationAndRows` change on purpose because the contract changes; each is re-verified after its diff is read. No v1 snapshot changes |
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
| The conversion gives a row the wrong date | Low | The time zone is named in each `USING` expression, so the session time zone plays no part; only test environments hold data; checked by hand on the local stack before review (Notes) |
| Two address links of one kind on the same day cannot be ordered by `valid_from` alone | Low | Nothing writes such links yet; the story that ends address links orders them, for example by `created_at` (Out of Scope) |
| An organisation created just after midnight in London during British Summer Time gets a date one day after the UTC date | Low | Intended: "today" is the date in London (spec 0012); `created_at` keeps the instant |

## Notes

- Branches: `MAV-19-store-organisation-and-address-validity-as-dates-spec` for this spec, then `MAV-19-store-organisation-and-address-validity-as-dates-slice-1`, both from `main`.
- Checking the conversion by hand, for "How to test": with the stack on `main`, create an organisation through v2 `POST /organisations`; apply changelog 1.7; the organisation's and its address links' `valid_from` read as the London date of their former instant, and `created_at` is unchanged.
- Specs 0003, 0005 and 0006 are delivered and are not edited; this spec records what it changes in Decisions.
- Dates in the examples are synthetic.
