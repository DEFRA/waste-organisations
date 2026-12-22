# MAV-64: Handle adding a subsidiary that already has a different parent organisation

| | |
|---|---|
| Type | Improvement: v2 `POST /organisations/{id}/subsidiaries/{service}` no longer refuses a subsidiary linked to another parent with `409 HAS_ANOTHER_PARENT`. It ends that subsidiary's links that overlap the joiner date, to whatever parent, and stores the new link, so a subsidiary moves parent in one request. `HAS_ANOTHER_PARENT` leaves the code and `/openapi/v2.json`. The other `409` reasons, validation, the request and response shapes, the schema and every v1 endpoint are unchanged |
| Priority | P3 (Low): it changes a v2 contract rule and should land before a service integrates with v2; no service consumes v2 yet (MAV-71), so nothing is blocked by it |
| Parent | MAV-10 Access to org data via Org API |
| Risk | Low (see Risks) |
| Source | Jira story MAV-64 as read on 18 December 2026 (context, Scenarios 1 to 7, out of scope, one open question; no comments), and as updated on 18 December 2026 (Scenario 1 checks `externalSubsidiaryId`; Scenarios 8 to 10 added; test data names D, X and a read client; MAV-23 no longer named as planned, and its open question answered); the author's answers of 18 December 2026, recorded in Decisions; spec 0010 (delivered), spec 0012 (delivered), spec 0013 (delivered), spec 0015 |

## Problem/Opportunity

A subsidiary can belong to only one parent on a given date in a service. When an RPD submission says that C is now a subsidiary of B, and C is still linked to A, the v2 endpoint refuses it with `409 HAS_ANOTHER_PARENT` and stores nothing (spec 0010 "Another parent"; spec 0013 "The rules"). The caller then has no way to make the move: the API has no way to end a link, and no story plans one (MAV-23, which would have removed a subsidiary with a leaver date, was deleted). A separate removal would also have made a move two requests, with a gap or a failure between them.

MAV-64 replaces MAV-18 Scenario 9. Adding C to B ends C's link with the other parent, using the date rule that MAV-18 Scenario 13 (spec 0013 "Records for the same parent") already applies to links with the same parent. The new link is then stored as in MAV-18 Scenario 1.

What is already in place:

- `SubsidiaryService.AddAsync` and `EvaluateAsync` (`src/Api/Services/SubsidiaryService.cs`) read every link of the request's subsidiaries in the service that covers a date (`FindSubsidiaryLinksAsync`). From the same rows they get the current link of each subsidiary and the `HAS_ANOTHER_PARENT` check in `ConflictOf`.
- `ConflictOf` checks the three reasons in order: `HAS_ANOTHER_PARENT`, `PARENT_IS_SUBSIDIARY`, `SUBSIDIARY_IS_PARENT`. `UNCHANGED` items are not checked.
- `OutcomeOf` runs after the conflict check and assumes that a current link always has this parent. A current link with another joiner date gives `UPDATED`, and the new link keeps its `ExternalSubsidiaryId`. No current link gives `CREATED`, a new link with no `ExternalSubsidiaryId`.
- `LinksToThisParentThatOverlap` and `SaveEndedThenNewAsync` end each overlapping link to this parent at the later of its `ValidFrom` and the joiner date. Within one transaction, the ended links are saved before the new links, because `ux_subsidiary_current` (one current parent for each subsidiary in a service) is checked per statement.
- After a `ux_subsidiary_current` violation, `AddAsync` evaluates the request once more against the committed rows (spec 0010, Decisions, "Evaluated again").
- `GetAsync` (spec 0012) lists the organisations whose link with the parent is active on today's London date: `ValidFrom <= today` and `ValidTo` empty or after today.
- `SubsidiaryConflictReason.HasAnotherParent` (`src/Api/Services/AddSubsidiariesResult.cs`) is named in `SubsidiaryConflictResponse` (`src/Api/Dtos/SubsidiaryConflictResponse.cs`), in the description of `Post` (`src/Api/Endpoints/Organisations/Subsidiaries/Post.cs`), in the v2 OpenAPI snapshot and in the `409` snapshot of `PostTests`.

Who benefits: RPD (Submit Data), which can record a change of parent in the request that reports it. Meet Obligations, the calculators and Manage Account (MAV-19, MAV-20), whose reads of a group show the subsidiary under its new parent from the joiner date.

## Proposed Solution

### The move

A link of C is a row in `subsidiary` with C as its child. Its period runs from `ValidFrom` up to but not including `ValidTo`, open-ended when `ValidTo` is empty (spec 0013 "Periods and overlap"; MAV-63).

When an item for subsidiary C with joiner date J is stored under parent P (the path `id`) as `CREATED` or `UPDATED`, every link of C in the service of the path that overlaps J is ended, whatever its parent. Its `ValidTo` becomes the later of its own `ValidFrom` and J:

- a current link to another parent A ends at J (Jira Scenario 1), or at its own `ValidFrom` when J is before it (Jira Scenario 3). It then covers no date;
- an ended link to A whose `ValidTo` is after J gets the same `ValidTo` (Jira Scenario 2);
- a link whose `ValidTo` is on or before J, or that covers no date, is not touched (Jira Scenario 4);
- links to P are ended by the same rule, which is spec 0013's "Records for the same parent" unchanged;
- links to several other parents that overlap J are all ended.

After a `201`, no two links of C in the service cover the same date, whatever their parents.

The overlap test is spec 0013's `Overlaps`. `LinksToThisParentThatOverlap` loses its parent condition and becomes `LinksThatOverlap`. The rows it reads are already the rows of `FindSubsidiaryLinksAsync`, so no new query is added.

### Outcomes

`IsUnchanged` does not change: an item is `UNCHANGED` only when C's current link has P as its parent and J as its `ValidFrom`. It writes nothing and ends nothing.

`OutcomeOf` gives:

| C's current link | Status | New link |
|---|---|---|
| None | `CREATED` | No `ExternalSubsidiaryId`, as today |
| With another parent | `CREATED` | No `ExternalSubsidiaryId`: the other parent's external id is not carried over |
| With P, `ValidFrom` J | `UNCHANGED` | None |
| With P, another `ValidFrom` | `UPDATED` | Keeps the current link's `ExternalSubsidiaryId`, as today |

The comment on `OutcomeOf`, "a current link here always has this parent", is replaced.

### The conflict check

`HAS_ANOTHER_PARENT` is removed from `ConflictOf`. The other two rules of spec 0013 keep their order, their overlap test and their `parentOrganisationId`:

1. `PARENT_IS_SUBSIDIARY`: P has a link as a child that overlaps J.
2. `SUBSIDIARY_IS_PARENT`: C has a link as a parent that overlaps J.

An item linked to another parent is checked against these two like any other item. Whenever an item is refused, the request is `409`, every refused item is listed in request order, and nothing is stored or ended (Jira Scenario 5). Another parent's link to C keeps its `ValidTo`.

`SubsidiaryConflictReason.HasAnotherParent` is deleted. `SubsidiaryConflict.ParentOrganisationId` is documented as the parent of the parent for `PARENT_IS_SUBSIDIARY`, and null otherwise.

### Concurrent requests

Two concurrent requests that add C to different parents are serialised by `ux_subsidiary_current`, as today. The request that commits second fails on the index and is evaluated again against the committed rows. Its retry then sees the first request's link as a link to another parent, ends it by "The move" and stores its own. Both requests return `201` with C `CREATED`. C's one current link has the parent of the request that committed second. The other new link is ended at that joiner date, or at its own `ValidFrom` when that is later. Two requests in sequence give the same result. No code changes for this; the outcome of the retry follows from the rules above.

### Logging

When a request ends one or more links whose parent is not P, `EvaluateAsync` logs one `Information` entry after the save:

```text
Ended {EndedLinkCount} links to other parents for subsidiaries of organisation '{OrganisationId}' in service '{Service}'
```

The entry has the count, the parent id of the path and the service, as the existing entries do. It has no subsidiary id and no id of the other parents. A request that ends only links to P does not log this entry. The existing entries are unchanged.

### OpenAPI

`/openapi/v2.json`:

- the `reason` enum of `SubsidiaryConflictResponse` lists `PARENT_IS_SUBSIDIARY` and `SUBSIDIARY_IS_PARENT`; its description follows the `<summary>` of `Reason`;
- the description of `parentOrganisationId` names `PARENT_IS_SUBSIDIARY` only;
- the endpoint description drops "A subsidiary with another parent (HAS_ANOTHER_PARENT)". It says that a subsidiary linked to another parent is moved: its links that overlap the joinerDate end on the joinerDate, or on their own start when that is later. It names `PARENT_IS_SUBSIDIARY` and `SUBSIDIARY_IS_PARENT` as the `409` reasons.

The request and response schemas do not change. `OpenApiTests.OpenApiV2_VerifyAsExpected` is re-verified after its diff is read, and the diff shows only those changes. `/openapi/v1.json` does not change.

### Code layout

| Path | Change |
|---|---|
| `src/Api/Services/SubsidiaryService.cs` | `ConflictOf` without `HAS_ANOTHER_PARENT`; `LinksThatOverlap` in place of `LinksToThisParentThatOverlap`; `OutcomeOf` gives `CREATED` when the current link has another parent; the log entry of "Logging"; the class summary names spec 0016 for the move |
| `src/Api/Services/AddSubsidiariesResult.cs` | `HasAnotherParent` removed; the documentation of `ParentOrganisationId` and of `SubsidiaryStatus.Created` follows "Outcomes" |
| `src/Api/Dtos/SubsidiaryConflictResponse.cs` | The summaries of `Reason` and `ParentOrganisationId` follow the enum |
| `src/Api/Endpoints/Organisations/Subsidiaries/Post.cs` | The description of "OpenAPI" |
| `tests/Api.Tests/Endpoints/OpenApi/Snapshots/OpenApiTests/OpenApiTests.OpenApiV2_VerifyAsExpected.verified.json` | Re-verified |
| `tests/Api.Tests/Endpoints/Organisations/Subsidiaries/Snapshots/PostTests/PostTests.WhenSubsidiaryConflicts_ShouldBeConflict.verified.json` | Re-verified: its `HAS_ANOTHER_PARENT` item becomes `PARENT_IS_SUBSIDIARY` with the same `parentOrganisationId` |

No changelog, entity, DTO shape, route, look-up, NuGet package, Mongo or v1 code changes. `README.md` does not change: it describes no v2 rule.

### Tests

Two `*.verified.*` snapshots change on purpose, the v2 OpenAPI document and the `409` of `PostTests`; each is re-verified after its diff is read. No v1 snapshot changes. Test data is synthetic. Integration tests create organisations through the v2 `POST /organisations` and store ended links through `PostgresDbContext`, as specs 0010 and 0013 do.

| Project | Test |
|---|---|
| `Api.Tests` (`Services/SubsidiaryServiceTests.cs`) | The full set of cases of the move, with the look-ups replaced: a current link to another parent is ended at J (Scenario 1), or at its own `ValidFrom` when that is later (Scenario 3); an ended link to another parent with `ValidTo` after J is ended at J (Scenario 2); one with `ValidTo` equal to J, one before J and one that covers no date are not touched (Scenario 4); links to two other parents that overlap J are both ended (Scenario 8); a link to P and a link to another parent that both overlap J are both ended; the moved item is `CREATED` with no `ExternalSubsidiaryId`; an `UPDATED` item whose earlier J overlaps an ended link to another parent ends that link too and keeps its `ExternalSubsidiaryId` (Scenario 9); the ended links are saved before the new link in one transaction. The conflict rules: an item linked to another parent that also meets `SUBSIDIARY_IS_PARENT`, or whose parent meets `PARENT_IS_SUBSIDIARY`, is refused with that reason; a refusal of any item saves and ends nothing (Scenario 5). Logging: one entry with the count of links ended to other parents, the parent and the service when there are any, and none when only links to P are ended. The retry after a `ux_subsidiary_current` violation, where the second look-up holds another parent's current link, gives `CREATED` and ends that link. The `ForAnotherParent_*` cases and the `HasAnotherParent` rows of the other tables are replaced by these; every other case keeps its expectation |
| `Api.Tests` (`Mapping/SubsidiaryExtensionsTests.cs`, `Endpoints/Organisations/Subsidiaries/PostTests.cs`) | Their `HasAnotherParent` rows use `ParentIsSubsidiary`; the `409` snapshot is re-verified. The endpoint's routes do not change, so no new case |
| `Api.Tests` (`Endpoints/OpenApi/OpenApiTests.cs`) | v2 snapshot re-verified; v1 snapshot unchanged |
| `Api.IntegrationTests` (`Scenarios/AddSubsidiariesExistingLinkTests.cs`) | Against Postgres, what is stored: Scenario 1, and Scenario 3, each checking both links of C. `DateChangeWithASubsidiaryOfAnotherParent_ShouldBeConflictAndChangeNoRow` becomes `MoveWithASubsidiaryThatIsAParent_ShouldBeConflictAndChangeNoRow` (Scenario 5): C linked to A and D a parent, adding C and D to B gives `409` `SUBSIDIARY_IS_PARENT` for D only, and C's links are unchanged. `SubsidiaryWhoseLinkEndsAfterTheJoinerDate_ShouldBeConflictAndOnTheJoinerDateBeCreated` becomes `SubsidiaryWhoseLinkEndsAfterTheJoinerDate_ShouldEndThatLinkOnTheJoinerDateAndBeCreated` (Scenario 2): `201`, A–C ends at J. `OneSubsidiaryAddedToTwoParentsConcurrently_ShouldBeCreatedOnceAndConflictOnce` becomes `..._ShouldBothBeCreatedAndLeaveOneCurrentLink` (Scenario 10): both `201` `CREATED`, one current link, and the other link ends at J. `DateChangeWithARacedNewSubsidiary_ShouldBeConflictAndKeepTheStoredLink` becomes `DateChangeWithARacedNewSubsidiary_ShouldUpdateAndEndTheRacedLink` and keeps its race: `201`, the redated item `UPDATED`, the raced item `CREATED`, and the raced link of the second parent ended. `SubsidiaryWhoseLinkWasEnded_ShouldBeAddedToAnotherParent` already covers Scenario 4 and is unchanged |
| `Api.IntegrationTests` (`Scenarios/GetSubsidiariesTests.cs`) | One case for Scenarios 6 and 7 through the API: C added to A, then to B, both with joiner dates before today's London date; `GET` for A gives `200` without C, and `GET` for B gives `200` with C |
| `Api.V1.Tests` | No test or snapshot changes; every test passes as it is |

### Work breakdown

One pull request, because the work is one behaviour. Removing `HAS_ANOTHER_PARENT` without ending the other link would leave C with two parents, and ending the link is unreachable while the refusal stays, so neither half can be released alone (author, 18 December 2026). Criterion 11 holds for the slice as a whole.

| Slice | Work | Criteria | Size | Verified by |
|---|---|---|---|---|
| 1 | "The move", "Outcomes", "The conflict check", "Concurrent requests", "Logging" and "OpenAPI": `LinksThatOverlap`, `OutcomeOf` for a move, `ConflictOf` without `HAS_ANOTHER_PARENT`, the log entry, the enum value removed, the documentation and endpoint description, and the two re-verified snapshots | 1 to 12 | `near the guide` | The move, the outcomes, the remaining conflict rules and the log entry, full cases: unit, `SubsidiaryServiceTests` in `Api.Tests`. The `409` body and the mapping: `PostTests` and `SubsidiaryExtensionsTests` in `Api.Tests`. The document: `OpenApiTests` in `Api.Tests`. What is stored and the race on `ux_subsidiary_current`, against Postgres: `AddSubsidiariesExistingLinkTests` in `Api.IntegrationTests`. The read after a move: `GetSubsidiariesTests` in `Api.IntegrationTests`. `Api.V1.Tests` unchanged; the full gate |

## Acceptance Criteria

- [ ] 1. Adding C to B with joiner date J, when C has a current link to A in the service with `ValidFrom` on or before J, returns `201` with C `CREATED`, sets the A–C link's `ValidTo` to J, and stores a B–C link with `ValidFrom` J and no `ValidTo`; the new link has no `externalSubsidiaryId` (Jira Scenario 1).
- [ ] 2. When C's link to A has a `ValidTo` after J, its `ValidTo` becomes J, and the B–C link is stored as in criterion 1 (Jira Scenario 2).
- [ ] 3. When J is before the `ValidFrom` of C's link to A, that link's `ValidTo` becomes its own `ValidFrom`, and a B–C link with `ValidFrom` J is stored (Jira Scenario 3).
- [ ] 4. A link of C whose `ValidTo` is on or before J, or that covers no date, is not changed, and the B–C link is stored (Jira Scenario 4).
- [ ] 5. Every link of C in the service that overlaps J, to any parent other than B and to B itself, is ended at the later of its `ValidFrom` and J, for `CREATED` and `UPDATED` items alike. After a `201`, no two links of C in the service cover the same date (Jira Scenarios 8 and 9).
- [ ] 6. A moved item's new link has no `externalSubsidiaryId`. An item whose current link is with B and J is still `UNCHANGED`, ends nothing and is not checked. An item whose current link is with B and has another `ValidFrom` is still `UPDATED` and keeps its `externalSubsidiaryId` (Jira Scenarios 1 and 9).
- [ ] 7. When any item is refused with `PARENT_IS_SUBSIDIARY` or `SUBSIDIARY_IS_PARENT`, the response is `409`, and no link is added or ended, including C's link to another parent. An item linked to another parent is refused for these reasons in the order of spec 0013 (Jira Scenario 5).
- [ ] 8. After a move with a joiner date on or before today's London date, `GET /organisations/A/subsidiaries/rpd` returns `200` without C and `GET /organisations/B/subsidiaries/rpd` returns `200` with C (Jira Scenarios 6 and 7).
- [ ] 9. `HAS_ANOTHER_PARENT` is no longer returned, in the code or in `/openapi/v2.json`. The `409` `reason` lists `PARENT_IS_SUBSIDIARY` and `SUBSIDIARY_IS_PARENT` only, and `parentOrganisationId` is documented for `PARENT_IS_SUBSIDIARY` only; the endpoint description describes the move; the request and response schemas are unchanged; `/openapi/v1.json` is unchanged.
- [ ] 10. Two concurrent requests that add C to two different parents both return `201` with C `CREATED`, and leave C with one current link, to the parent whose request committed second, with the other new link ended (Jira Scenario 10).
- [ ] 11. Every other behaviour is unchanged. Validation, unknown organisation or service, `401`, `403` and version errors behave as in MAV-18 Scenarios 2, 3, 7 and 8. The existing tests keep their expectations, apart from those that "Tests" names. No changelog is added and no NuGet package is added. `Api.V1.Tests` passes with no test or snapshot changed, and the full gate passes.
- [ ] 12. A request that ends links to other parents logs one `Information` entry with their count, the parent id and the service, and no other id. A request that ends only links to B does not log it.

## Out of Scope

- `PARENT_IS_SUBSIDIARY` and `SUBSIDIARY_IS_PARENT`: unchanged (MAV-18 Scenarios 10 and 11; spec 0013).
- Ending a subsidiary's link without adding it to another parent: no story plans it. For now a link ends only when the subsidiary moves (Decisions, "Leaving a parent").
- Who may move a subsidiary away from another parent, and telling the previous parent or its service.
- Validation, unknown organisation or service, and missing credentials: unchanged (MAV-18 Scenarios 2, 3, 7 and 8).
- Carrying the other parent's `externalSubsidiaryId` to the new link.
- A history or audit table of moves beyond the ended row and the log entry.
- Services other than `rpd`, and every v1 endpoint.

## Decisions

| Topic | Decision |
|---|---|
| Move instead of refuse | Adding a subsidiary linked to another parent ends that link and stores the new one (MAV-64). This supersedes spec 0010, Decisions, "Another parent", and spec 0013, Decisions, "`HAS_ANOTHER_PARENT` by period", together with the `HAS_ANOTHER_PARENT` row of spec 0013 "The rules" and its criterion 3 |
| Which links end | Every link of C in the service that overlaps J, whatever its parent, ends at the later of its `ValidFrom` and J (author, 18 December 2026). This widens spec 0013 "Records for the same parent" from the same parent to any parent, so one rule covers both and C never has two parents on one date. Like spec 0013, it moves only the end of a link, never its `ValidFrom`, and only to a date the link already covered |
| `HAS_ANOTHER_PARENT` removed | The enum value, its wire value and its documentation are removed (author, 18 December 2026), as spec 0013 removed `CIRCULAR_RELATIONSHIP`. No service consumes v2 yet (MAV-71), so removing a documented value breaks no caller. This supersedes spec 0013, Decisions, "Precedence", in its first reason only: the order is now `PARENT_IS_SUBSIDIARY`, then `SUBSIDIARY_IS_PARENT`. It also supersedes spec 0013, Decisions, "Reported parent", for `HAS_ANOTHER_PARENT` |
| Status of a move | `CREATED` with a new link and no `externalSubsidiaryId`: the item gets a new link to B, as MAV-18 Scenario 1 does. The response's status values are unchanged |
| Concurrent moves | Both requests return `201`, and the request that commits second decides C's parent (author, 18 December 2026), the same result as two requests in sequence. This supersedes the `HAS_ANOTHER_PARENT` outcome of spec 0010's criterion 10 for two different parents; identical concurrent requests still give one link |
| Logging | One `Information` entry with the count of links ended to other parents, the parent id and the service (author, 18 December 2026), so operations can see that a move happened. No subsidiary or other-parent id is logged, as in the existing entries |
| Priority | P3 (author, 18 December 2026). Jira shows Lowest; the spec records P3 because the change alters a v2 rule before a service integrates |
| Snapshots | `OpenApiTests.OpenApiV2_VerifyAsExpected` and `PostTests.WhenSubsidiaryConflicts_ShouldBeConflict` change on purpose, because a reason is removed; each is re-verified after its diff is read |
| Jira wording | MAV-64 was updated on 18 December 2026, after refinement with the author. Its Out of scope, Links and Open questions no longer name MAV-23 as a planned story, and its open question is recorded as answered (Decisions, "Leaving a parent"). Also: Scenario 1 also checks that the moved link has no `externalSubsidiaryId` (criteria 1 and 6); new Scenario 8, "Subsidiary linked to more than one other parent" (criterion 5); new Scenario 9, "Subsidiary already linked to the new parent, with an earlier link to another parent" (criteria 5 and 6); new Scenario 10, "Two parents add the same subsidiary at the same time" (criterion 10). The log entry (criterion 12), the OpenAPI change (criterion 9, from the story's context) and the regression criterion (11, from its Out of scope) have no scenario |
| Leaving a parent | MAV-23 (DELETE with a leaver date) has been deleted (author, 18 December 2026). For now a subsidiary leaves a parent only by moving to another parent; ending a link with no new parent is out of scope, and no story plans it. This answers MAV-64's open question. Spec 0013's Dependencies and Risks name MAV-23; that spec is delivered and is not edited |
| Spec number | 0016, the next after 0015 |
| One slice | One pull request (author, 18 December 2026) |

## Open Questions

None. MAV-64's question, whether `DELETE /organisations/{id}/subsidiaries/{service}` (MAV-23) is still how a subsidiary leaves a parent, was answered on 18 December 2026 (Decisions, "Leaving a parent").

## Dependencies

- Spec 0010, delivered: the endpoint, the table, `ux_subsidiary_current` and the retry.
- Spec 0013, delivered: the overlap test, the remaining two rules and "Records for the same parent", which this widens.
- Spec 0012, delivered: the read that Scenarios 6 and 7 check; it does not change.
- None on other teams.

## Risks

| Risk | Level | Mitigation |
|---|---|---|
| A caller moves a subsidiary by mistake, for example with the wrong `organisationId`, and the old parent loses it silently | Low | The old link is ended, not deleted, so it can be found from its `ValidTo` and `updated_at`, and the log entry records that a move happened. Who may move a subsidiary is out of scope (MAV-64) |
| A back-dated joiner date ends a link to another parent at its own `ValidFrom`, so that link covers no date and the old parent's history for C disappears from reads | Low | The rule is MAV-64's Scenario 3 and spec 0013's. The row stays in `subsidiary` with its `ValidFrom` |
| Two concurrent moves of one subsidiary leave it under whichever request committed second | Low | As for two sequential requests. Links are written by one consumer processing submissions (spec 0013, Risks) |
| Three or more concurrent requests that move one subsidiary to different parents can give some of them `500`, where `409` was returned before this spec: a request is evaluated once more after a `ux_subsidiary_current` violation, and a second violation is thrown (spec 0010, Decisions, "Evaluated again") | Low | Accepted for this slice (author, 21 December 2026). A failed request is rolled back and stores nothing. No service consumes v2 yet, and links are written by one consumer processing submissions (spec 0013, Risks). A fix is separate work, to land before a service integrates with v2 |
| A story that later ends links with a leaver date would let a move with a joiner date before that leaver date move it earlier | Low | The same risk spec 0013 recorded for the same parent, against MAV-23. No such story exists since MAV-23 was deleted; one written later decides whether that is acceptable |

## Notes

- Branches: `MAV-64-move-a-subsidiary-to-a-new-parent-spec` for this spec, then `MAV-64-move-a-subsidiary-to-a-new-parent-slice-1`, both from `main`.
- Specs 0010, 0012 and 0013 are delivered and are not edited; this spec records what it changes in Decisions.
- "How to test" for the slice: with write credentials and `version=2`, create A, B and C. Add C to A with joiner date 2026-09-01, then add C to B with 2026-10-15, and expect `201` with C `CREATED`. In `subsidiary`, A–C should have `valid_to` 2026-10-15 and B–C should have `valid_from` 2026-10-15 and no `valid_to`. With read credentials, `GET` A's subsidiaries should not list C and `GET` B's should. No changelog needs applying.
- Ids and dates in the examples are synthetic.
