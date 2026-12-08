# MAV-18: A subsidiary cannot be a parent

| | |
|---|---|
| Type | Improvement: the v2 `POST /organisations/{id}/subsidiaries/{service}` of spec 0010 refuses a link that would make an organisation a parent and a subsidiary in overlapping periods, judges "another parent" by overlapping periods instead of by current links, drops the circle check, which can no longer fire, and ends every overlapping record for the same parent when a subsidiary is stored, so its records never cover the same date twice. No schema change; every v1 endpoint and every other v2 endpoint is unchanged |
| Priority | P2 (Medium): a change to the rules of MAV-18, which is In Progress in MAV-10; no service consumes v2 yet, and it should land before MAV-19 and MAV-20 read the table |
| Parent | MAV-10 Access to org data via Org API |
| Risk | Low (see Risks) |
| Source | The author's request and answers of 7 December 2026, recorded in Decisions; spec 0010 (delivered in #296, #298 and #301); Jira story MAV-18 as updated on 7 and 8 December 2026 (business rules, Scenarios 9 to 13) |

## Problem/Opportunity

Spec 0010 lets an organisation be a subsidiary and a parent at once: with B a subsidiary of A, C can be added under B, giving a group of more than one level. The rule the team wants is that a subsidiary cannot be a parent in any period in which it is a subsidiary. With B a subsidiary of A from `valid_from` until `valid_to`, B cannot be the parent of C at any date t with `valid_from <= t < valid_to`, and A cannot be put under another parent while it has subsidiaries.

Groups are then one level deep, and a circle of links can no longer form: every circle has an organisation that is both a parent and a subsidiary.

What is already in place (spec 0010):

- `SubsidiaryService.AddAsync` (`src/Api/Services/SubsidiaryService.cs`) checks, for each item with no current link to the parent, whether it has a current link to another parent (`HAS_ANOTHER_PARENT`) or is an ancestor of the parent (`CIRCULAR_RELATIONSHIP`, through `FindAncestorIdsAsync` and `FindCurrentParentIdAsync`).
- A link is current when it has no `valid_to`. Its `valid_from` plays no part, and ended rows never block.
- `SubsidiaryConflictReason` (`src/Api/Services/AddSubsidiariesResult.cs`) has `HasAnotherParent` and `CircularRelationship`. `SubsidiaryConflictResponse` and `SubsidiaryExtensions` map them to the `409` body, and the v2 OpenAPI document lists their wire values.
- The table `subsidiary` has `ix_subsidiary_parent_organisation_id`, `ix_subsidiary_child_organisation_id` and `ux_subsidiary_current` (one current parent for a subsidiary in a service).

Who benefits: Meet Obligations, the calculators and Manage Account (MAV-19, MAV-20), which read a group as a parent and its subsidiaries, with no nested groups to resolve.

## Proposed Solution

### Periods and overlap

A `subsidiary` row covers the half-open period `[valid_from, valid_to)`, open-ended when `valid_to` is null. A row with `valid_from = valid_to`, which spec 0010 writes when a joiner date is corrected to an earlier one, covers no date.

An item that would be stored with joiner date J covers `[J, ∞)`. A stored row overlaps it when:

```text
valid_from < valid_to (or valid_to is null)  AND  (valid_to is null OR valid_to > J)
```

So a row that ends on J or before does not block, and a current row always does.

### The rules

For each item that would be `CREATED` or `UPDATED`, with parent P (the path `id`), subsidiary C (the item's `organisationId`) and joiner date J, in the service of the path:

| Reason | Refused when | `parentOrganisationId` |
|---|---|---|
| `HAS_ANOTHER_PARENT` | C has a row as the child of a parent other than P that overlaps J | The parent of that row |
| `PARENT_IS_SUBSIDIARY` | P has a row as a child that overlaps J | The parent of that row: P's parent |
| `SUBSIDIARY_IS_PARENT` | C has a row as a parent that overlaps J | Omitted |

- An item gets one reason, the first in the order of the table.
- When several rows give the same reason, `parentOrganisationId` comes from the current one if there is one, otherwise from the overlapping row with the latest `valid_from`.
- An `UPDATED` item is checked against its new joiner date. An `UNCHANGED` item writes nothing and is not checked.
- C's rows with P as their parent never give `HAS_ANOTHER_PARENT`.
- As in spec 0010, any refused item makes the whole request a `409` that lists every refused item in request order, and nothing is stored or changed.
- The checks run where spec 0010 runs its conflict check, after validation and the look-ups of the parent and the subsidiaries, and again in the evaluation after a `ux_subsidiary_current` violation.

A request cannot conflict with itself. Its items are all children of P, and no item can be P (spec 0010, the `400` for an `organisationId` equal to the path `id`).

The `409` body keeps the shape of spec 0010:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.10",
  "title": "Subsidiaries cannot be added",
  "status": 409,
  "detail": "One or more subsidiaries cannot be added to this organisation.",
  "subsidiaries": [
    {
      "organisationId": "0199c0f6-2a3b-7d4e-8f5a-6c7d8e9f0a1b",
      "reason": "PARENT_IS_SUBSIDIARY",
      "parentOrganisationId": "0199c0f5-9d8c-7b6a-8e4d-3c2b1a0f9e8d"
    },
    { "organisationId": "0199c0f6-3b4c-7e5f-9a6b-7d8e9f0a1b2c", "reason": "SUBSIDIARY_IS_PARENT" }
  ]
}
```

### Records for the same parent

Spec 0010 ends the current record of an `UPDATED` item on the later of its `valid_from` and the new joiner date. It leaves older records for the same parent and subsidiary as they are, so a series of corrections can leave two records that cover the same dates. Adding C under P from 2026-09-01, correcting to 2026-10-15 and then to 2026-09-15 leaves `[2026-09-01, 2026-10-15)` and `[2026-09-15, ∞)`. The read of spec 0012 would then list C twice under P between 2026-09-15 and 2026-10-15.

So when an item is stored with joiner date J, whether `CREATED` or `UPDATED`, every record of C with P as its parent, in the service, that overlaps J is ended at the later of its own `valid_from` and J:

- for the current record, this is spec 0010's rule for both a later and an earlier joiner date;
- an ended record that overlaps J gets that `valid_to` too. In the example, `[2026-09-01, 2026-10-15)` becomes `[2026-09-01, 2026-09-15)`;
- a record that ends on or before J, or covers no date, is not touched.

After a `201`, no two records of C with P as their parent cover the same date. These records are ended before the new record is stored, in the same transaction and save order as spec 0010's ended rows.

### The circle check

`CIRCULAR_RELATIONSHIP` is removed. With `PARENT_IS_SUBSIDIARY` and `SUBSIDIARY_IS_PARENT`, a link that would close a circle is refused for one of them first: with B under A, adding A under B is `PARENT_IS_SUBSIDIARY` (B is a subsidiary). `FindAncestorIdsAsync`, `FindCurrentParentIdAsync` and `SubsidiaryConflictReason.CircularRelationship` are deleted.

### Persistence

`SubsidiaryService` reads, untracked, in one query each:

- on every request: the rows of the service whose child is one of the request's subsidiaries and that cover a date. This replaces `FindCurrentLinksAsync`: the current link of each subsidiary, the one with no `valid_to`, decides whether an item is `CREATED`, `UPDATED` or `UNCHANGED`. The same rows give `HAS_ANOTHER_PARENT` and the records for the same parent that "Records for the same parent" ends;
- only when an item would be `CREATED` or `UPDATED`: the rows of the service whose child is P and that cover a date;
- only when an item would be `CREATED` or `UPDATED`: the rows of the service whose parent is one of the request's subsidiaries and that cover a date.

The overlap test runs in memory for each item's J. Each look-up stays a `protected virtual` seam, as in spec 0010, so the unit tests can replace it. The existing indexes on `child_organisation_id` and `parent_organisation_id` serve the three queries.

Writes change in one way: the rows ended for an item are every record of "Records for the same parent", not only the current one. A request that ends any row uses spec 0010's transaction, with the ended rows saved before the new rows. The retry after a `ux_subsidiary_current` violation and the log entries are unchanged.

### Code layout

| Path | Change |
|---|---|
| `src/Api/Services/SubsidiaryService.cs` | The overlap test, the three rules with their precedence, the three look-ups above, and the ending of every overlapping record for the same parent; the ancestor walk and `FindCurrentLinksAsync` removed; the class summary and remarks name spec 0013 |
| `src/Api/Services/AddSubsidiariesResult.cs` | `SubsidiaryConflictReason`: `HasAnotherParent`, `ParentIsSubsidiary` (`PARENT_IS_SUBSIDIARY`), `SubsidiaryIsParent` (`SUBSIDIARY_IS_PARENT`); `CircularRelationship` removed; `ParentOrganisationId` documented for the first two |
| `src/Api/Dtos/SubsidiaryConflictResponse.cs`, `src/Api/Mapping/SubsidiaryExtensions.cs` | The documented reasons follow the enum; a null `parentOrganisationId` is still omitted |
| `src/Api/Endpoints/Organisations/Subsidiaries/Post.cs` | The description sentence for the `409` names the three reasons |

No changelog, entity, DTO shape, endpoint, NuGet package or v1 code changes. `README.md` does not change: it has no section on the v2 endpoints since `444117a`, and mentions `subsidiary` only for changelog 1.6.

### OpenAPI

`/openapi/v2.json`: the `reason` of the `409` item lists `HAS_ANOTHER_PARENT`, `PARENT_IS_SUBSIDIARY` and `SUBSIDIARY_IS_PARENT`, and the endpoint description changes with it. `OpenApiTests.OpenApiV2_VerifyAsExpected` is re-verified after its diff is read and shows only those changes. `/openapi/v1.json` does not change.

### Tests

`*.verified.*` snapshots are frozen artefacts. Two change on purpose, each re-verified after its diff is read: `OpenApiTests.OpenApiV2_VerifyAsExpected` and `PostTests.WhenSubsidiaryConflicts_ShouldBeConflict`, whose `CIRCULAR_RELATIONSHIP` item becomes one of the new reasons. Test data is synthetic. Integration tests create organisations through the v2 `POST /organisations`, and store ended rows through `PostgresDbContext`, as spec 0010 does.

| Project | Test |
|---|---|
| `Api.Tests` (`Services/SubsidiaryServiceTests.cs`) | The full set of cases of each rule, with the look-ups replaced. For each reason: a current row blocks; an ended row with `valid_to > J` blocks; one with `valid_to = J` and one with `valid_to < J` do not; a row with `valid_from = valid_to` does not. `HAS_ANOTHER_PARENT` ignores rows with P as their parent. Precedence when an item meets two or three rules. `parentOrganisationId`: from the current row, else from the overlapping row with the latest `valid_from`. An `UPDATED` item to an earlier date that overlaps is refused, and an `UNCHANGED` item is not checked. Several refused items are all listed and nothing is saved. The former circle cases of two and three organisations give `PARENT_IS_SUBSIDIARY`. The retry after a `ux_subsidiary_current` violation applies the new rules. Records for the same parent: an ended record that overlaps J is ended at J, or at its own `valid_from` when that is later; one that ends on or before J is not touched; for `CREATED` and for `UPDATED`. The stub of these tests drops its overrides of `FindCurrentLinksAsync` and `FindCurrentParentIdAsync` and replaces the new look-ups, so their set-up changes; every case of spec 0010 keeps its expectations, except the circle cases, which are replaced |
| `Api.Tests` (`Mapping/SubsidiaryExtensionsTests.cs`, `Endpoints/Organisations/Subsidiaries/PostTests.cs`) | Each reason maps to its wire value; `parentOrganisationId` is omitted for `SUBSIDIARY_IS_PARENT`; the `409` snapshot carries the new reasons |
| `Api.Tests` (`Endpoints/OpenApi/OpenApiTests.cs`) | v2 snapshot re-verified; v1 snapshot unchanged |
| `Api.IntegrationTests` (`Scenarios/AddSubsidiariesExistingLinkTests.cs`, or a new `Scenarios/SubsidiaryHierarchyTests.cs` on `AddSubsidiariesTestBase`) | Against Postgres, one case each: B under A, then C under B: `409` `PARENT_IS_SUBSIDIARY` naming A, no row added. B under A, then A under X: `409` `SUBSIDIARY_IS_PARENT`, no row added. B under A ended on 2026-03-01, then B under X from 2026-02-01: `409` `HAS_ANOTHER_PARENT` naming A; from 2026-03-01: `201`. B under A ended on 2026-03-01, then C under B from 2026-03-01: `201`. The former circle cases give `409` `PARENT_IS_SUBSIDIARY`. C added under P from 2026-09-01, then sent with 2026-10-15, then with 2026-09-15: `201` each time, and C's records with P are `[2026-09-01, 2026-09-15)`, `[2026-10-15, 2026-10-15)` and `[2026-09-15, ∞)`, so no two cover the same date. The other tests of spec 0010 pass, including the concurrency tests, with only the circle cases changed |
| `Api.V1.Tests` | No test or snapshot changes; every test passes as it is |

### Work breakdown

One pull request: the three rules share one overlap test and the same look-ups, and the author reviews them and the removal of the circle check as one decision (7 December 2026). Criterion 9 holds for the slice as a whole.

| Slice | Work | Criteria | Size | Verified by |
|---|---|---|---|---|
| 1 | "Periods and overlap", "The rules", "Records for the same parent", "The circle check" and "Persistence": the overlap test, the three rules with their precedence and `parentOrganisationId`, the three look-ups, the ending of overlapping records for the same parent, the enum, mapping and description changes, and the two snapshots. Removes the ancestor walk, `FindCurrentLinksAsync` and `CircularRelationship` | 1 to 10 | `over the guide: one set of rules on one overlap test, reviewed as one decision; about 210 production lines, the rest the full case set of each rule in Api.Tests and the Postgres cases (author, 8 December 2026)` | Every rule's full set of cases in `Api.Tests` (`SubsidiaryServiceTests`); the wiring through the `409` body in `Api.Tests` (`PostTests`, `SubsidiaryExtensionsTests`); one case per reason and the boundary on J against Postgres in `Api.IntegrationTests`; `Api.V1.Tests` unchanged; the full gate |

## Acceptance Criteria

- [ ] 1. Adding a subsidiary C to parent P with joiner date J returns `409` with `reason` `PARENT_IS_SUBSIDIARY` and `parentOrganisationId` P's parent when P has a row as a subsidiary in the service that overlaps J (current, or ended with `valid_to` after J), and stores or changes nothing (Jira Scenario 10).
- [ ] 2. Adding C to P with joiner date J returns `409` with `reason` `SUBSIDIARY_IS_PARENT` and no `parentOrganisationId` when C has a row as a parent in the service that overlaps J, and stores or changes nothing (Jira Scenario 11).
- [ ] 3. Adding C to P with joiner date J returns `409` with `reason` `HAS_ANOTHER_PARENT` and that row's parent when C has a row with another parent in the service that overlaps J, current or ended with `valid_to` after J, and stores or changes nothing (Jira Scenario 9).
- [ ] 4. A row whose `valid_to` is on or before J, and a row whose `valid_from` equals its `valid_to`, never blocks: the request returns `201` when no other rule applies (Jira Scenario 12).
- [ ] 5. An item already linked to P with another joiner date (`UPDATED`) is checked against the new date and refused when it overlaps; an item already linked to P with the same joiner date (`UNCHANGED`) is not checked.
- [ ] 6. Each refused item gets one reason, in the order `HAS_ANOTHER_PARENT`, `PARENT_IS_SUBSIDIARY`, `SUBSIDIARY_IS_PARENT`; every refused item is listed in request order; when several rows give a reason, `parentOrganisationId` comes from the current row, else from the overlapping row with the latest `valid_from`.
- [ ] 7. `CIRCULAR_RELATIONSHIP` is no longer returned or documented: with B under A, adding A under B returns `409` `PARENT_IS_SUBSIDIARY`, as does closing a circle of three; the `reason` in `/openapi/v2.json` lists `HAS_ANOTHER_PARENT`, `PARENT_IS_SUBSIDIARY` and `SUBSIDIARY_IS_PARENT` only (Jira Scenario 10).
- [ ] 8. Every other behaviour of spec 0010 is unchanged: its test cases keep their expectations, with only the circle cases replaced, including the concurrent requests of its criterion 10; the set-up of `SubsidiaryServiceTests` changes with the look-ups.
- [ ] 9. No changelog is added and no published one changes; `/openapi/v1.json` is unchanged; `Api.V1.Tests` passes with no test or snapshot changed; no NuGet package is added; the full gate passes.
- [ ] 10. When an item is stored with joiner date J, every record of that subsidiary with the same parent in the service that overlaps J is ended at the later of its `valid_from` and J, so no two of its records with that parent cover the same date: adding from 2026-09-01, then 2026-10-15, then 2026-09-15 leaves `[2026-09-01, 2026-09-15)`, `[2026-10-15, 2026-10-15)` and `[2026-09-15, ∞)` (Jira Scenario 13).

## Out of Scope

- Changing or ending stored rows that already break the rule (for example A → B → C stored under spec 0010): the rule applies to writes only.
- Enforcing the rule in the database (a trigger or exclusion constraint): see Risks.
- Removing a subsidiary from its parent and leaver dates (MAV-23).
- Reading subsidiaries (MAV-19, MAV-20).
- A request-level `409` reason: every reason is given for each item, because each depends on that item's joiner date.
- Services other than `rpd`.

## Decisions

| Topic | Decision |
|---|---|
| Both directions | A link is refused when the parent is a subsidiary and when the subsidiary is a parent (author, 7 December 2026). Refusing only the first would still allow nested groups, by putting an existing parent under another one |
| Overlapping periods | The new rules judge rows by overlap of `[valid_from, valid_to)` with `[J, ∞)`, ended rows included (author, 7 December 2026). This supersedes, for the conflict checks only, spec 0010's "A current link is a row with no `valid_to`… A row with a `valid_to` is a past record and does not count". "Current" still decides an item's outcome (`CREATED`, `UNCHANGED`, `UPDATED`) and `ux_subsidiary_current` |
| `HAS_ANOTHER_PARENT` by period | `HAS_ANOTHER_PARENT` uses the same overlap test (author, 7 December 2026), so a subsidiary cannot have two parents in overlapping periods. This changes spec 0010, Decisions, "Another parent", in one way: an ended link to another parent now blocks a joiner date before its `valid_to`. Once MAV-23 records leaver dates, a subsidiary can join a new parent from its leaver date onwards |
| Empty rows | A row with `valid_from = valid_to` covers no date and never blocks: it records a corrected joiner date (spec 0010, Decisions, "A link that already exists") |
| Circle check removed | The ancestor walk and `CIRCULAR_RELATIONSHIP` are removed from the code, the `409` body and `/openapi/v2.json` (author, 7 December 2026): with both new rules no circle can form. This supersedes spec 0010, Decisions, "Circle check" and "Circle walk", and the `CIRCULAR_RELATIONSHIP` part of its criterion 9 and of Jira Scenario 10. No service consumes v2 yet, so removing a documented value breaks no caller |
| `409` reasons | Two new per-item reasons, `PARENT_IS_SUBSIDIARY` with the parent's parent and `SUBSIDIARY_IS_PARENT` with no id, in the `subsidiaries` array of spec 0010's body (author, 7 December 2026). Per item, because the overlap depends on each item's joiner date |
| Precedence | One reason per item, `HAS_ANOTHER_PARENT` first as in spec 0010, then `PARENT_IS_SUBSIDIARY`, then `SUBSIDIARY_IS_PARENT` (author, 7 December 2026), so the body keeps one entry per refused item |
| Reported parent | When several rows give `HAS_ANOTHER_PARENT` or `PARENT_IS_SUBSIDIARY`, the current row's parent is given, otherwise the parent of the overlapping row with the latest `valid_from`: the link a caller most likely has to end first |
| `UPDATED` items | Checked against the new joiner date: an earlier date can reach back into a period where the organisation had the other role (author, 7 December 2026). `UNCHANGED` items write nothing and are not checked |
| Records for the same parent | When an item is stored with joiner date J, every record of it with the same parent that overlaps J is ended at the later of its `valid_from` and J (review of #312, 8 December 2026, accepted by the author that day). Spec 0010 ended only the current record, so a later and then an earlier correction left two records that cover the same dates, and the read of spec 0012 would list the subsidiary twice. For the current record the rule is spec 0010's. It changes the `valid_to` of a record that is already ended, which spec 0010, Risks, said never happens ("No record is overwritten"): only the end of a record is moved, never its `valid_from`, and only to a date it already covered. Jira Scenario 13 covers it (added 8 December 2026) |
| Existing data | Rows stored under spec 0010 that break the rule are left as they are (author, 7 December 2026): only test environments hold links |
| Snapshots | `OpenApiTests.OpenApiV2_VerifyAsExpected` and `PostTests.WhenSubsidiaryConflicts_ShouldBeConflict` change on purpose because the reasons change; each is re-verified after its diff is read. No v1 snapshot changes |
| Jira wording | MAV-18 was updated on 7 December 2026: a business rule that a subsidiary cannot be a parent, and a parent cannot be a subsidiary, in overlapping periods for the same service; Scenario 9 reworded for overlapping periods (criterion 3); Scenario 10, "Circular relationship", replaced by "Organisation is a subsidiary in an overlapping period" (criteria 1 and 7); new Scenario 11, "Subsidiary is a parent in an overlapping period" (criterion 2); new Scenario 12, "Periods that do not overlap" (criterion 4); and on 8 December 2026, new Scenario 13, "Records for the same organisation do not overlap" (criterion 10) |
| Spec number | 0013: number 0012 is taken by a feature in progress (author, 7 December 2026) |
| One slice | One pull request (author, 7 December 2026) |

## Open Questions

None. The update of Jira story MAV-18 was done on 7 December 2026 (Decisions, "Jira wording").

## Dependencies

- Spec 0010, delivered: the endpoint, the table and the service this changes.
- MAV-23 (backlog) will set leaver dates as `valid_to`, which the overlap test then reads. It must also decide what a back-dated re-join to the same parent does to a leaver date (Risks).

## Risks

| Risk | Level | Mitigation |
|---|---|---|
| Two concurrent requests, one adding C under B and one adding B under A, both pass the checks and store a nested group | Low | Links are written by one consumer processing submissions, as for the circle race of spec 0010; the database cannot express the rule without a trigger; a later story can serialise subsidiary writes per service if it is seen |
| A back-dated joiner date is refused because of history the caller does not see | Low | The `409` names the reason and, for two of them, the parent whose link overlaps |
| `HAS_ANOTHER_PARENT` now reads ended rows, so a correction that ends a row on a later date can block a move to a new parent before that date | Low | That row's period really does overlap; MAV-23 decides how leaver dates are corrected |
| Once MAV-23 stores leaver dates as `valid_to`, re-adding a subsidiary to the same parent with a joiner date before its leaver date ends that record at the joiner date ("Records for the same parent"), so the leaver date moves earlier with no trace of the old one | Low | Until MAV-23, only joiner-date corrections end records; MAV-23 decides whether that is acceptable, or whether such a re-join is refused or records the old leaver date (review of #312, 8 December 2026) |
| Stored rows that already break the rule stay | Low | Only test environments hold links; the integration fixture clears `subsidiary` each run |

## Notes

- Branches: `MAV-18-a-subsidiary-cannot-be-a-parent-spec` for this spec, then `MAV-18-a-subsidiary-cannot-be-a-parent-slice-1`.
- Spec 0010 is delivered and is not edited; this spec records what it changes in Decisions.
- Ids and dates in the examples are synthetic.
