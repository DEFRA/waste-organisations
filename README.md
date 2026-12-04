# Waste Organisations

An API for managing organisation data and their ongoing registrations in relation to EPR.

## Prerequisites

- .NET 10
- Docker

## Setup process

- Ensure .NET 10 SDK is installed
- Ensure a container runtime is installed

### Running locally via Docker

```bash
docker compose up -d
```

This starts Mongo and Postgres, runs Liquibase once to apply the changelog in `changelog/` to Postgres, and then starts the API.

### Running via .NET

Mongo and Postgres will be needed, with the Liquibase changelog applied to Postgres. They can be started as follows:

```bash
docker compose up mongodb postgres liquibase -d
```

Start the API as follows:

```bash
dotnet run --project ./src/Api --launch-profile Api
```

The same port (8085) is used for launch profile and Docker compose configuration, therefore only one can run at any one time.

### Documentation

API documentation can be viewed at http://localhost:8085/redoc/index.html once the service is running.

### Postgres schema changes

The Postgres schema is managed by the [Liquibase](https://docs.liquibase.com) changelog in `changelog/`, not by EF Core migrations. `changelog/db.changelog.xml` is the master file and includes the versioned files in order.

`db.changelog-1.1.xml` adds the organisation tables: `organisation`, `organisation_type`, `address_usagetype`, `address` and `organisation_address`. The EF Core entities that map them live in `src/Api/Data/Postgres/Entities`.

`db.changelog-1.3.xml` resets the v2 organisation rows (it deletes every `organisation_address`, `organisation` and `address` row) and adds the GOV.UK Design System (GDS) address columns `address_line_1`, `address_line_2`, `town_or_city`, `county` and `postcode` to `address`.

`db.changelog-1.4.xml` deletes the organisations whose address rows still hold the nine old parts (no `address_line_1`), with their links and those address rows, drops the eight old address columns, rebuilds `ux_address_values` over the six GDS columns, and adds three checks: `address_line_1` and `town_or_city` are not blank, and a `GB` address has a `postcode`.

`db.changelog-1.5.xml` adds the unique index `ux_organisation_companies_house_number` on `organisation.companies_house_number`, filtered to rows that have a number, so two organisations cannot hold the same Companies House number and any number of organisations can hold none.

`db.changelog-1.6.xml` adds the `subsidiary` table, one row for each link between a parent and a subsidiary organisation in a service, with two foreign keys to `organisation` (`fk_subsidiary_parent_organisation` and `fk_subsidiary_child_organisation`), three checks (`ck_subsidiary_service`: the service is `rpd`; `ck_subsidiary_not_self`: an organisation is not its own subsidiary; `ck_subsidiary_valid_to`: `valid_to` is not before `valid_from`), and the unique index `ux_subsidiary_current` on `child_organisation_id` and `service`, filtered to rows with no `valid_to`, so a subsidiary has at most one current parent in a service.

To change the schema:

- Add a new `changelog/db.changelog-1.N.xml` file (the next number after the latest one) containing the new changesets.
- Include it at the end of `changelog/db.changelog.xml`, in the same way `db.changelog-1.0.xml` is included.
- Never edit a changeset once it is published. Liquibase records a checksum for every changeset it has applied, so a change is always a new changeset.

Apply the changelog to the local database again as follows:

```bash
docker compose up liquibase
```

To inspect what has been applied to the local database:

```bash
docker compose exec postgres psql -U postgres -d waste_organisations -c 'select tag from databasechangelog'
```

### Stopping and clearing local resources

```bash
docker compose down
```

To remove local data:

```bash
docker compose down -v --remove-orphans
```

## API versioning

Clients request a version with the `Accept` header, not the URL path: `Accept: application/vnd.defra.waste-organisations+json; version=<n>`. Any other `Accept` value - absent, `application/json`, `*/*`, or our media type without a `version` parameter - is served v1. There is one version for the whole API, and v1 is the permanent default: it stays the default even after a v2 exists.

A version an endpoint does not support, or a malformed or ambiguous `version`, gets `406 Not Acceptable` with a problem details body (`detail: "Unsupported API version"`). Authentication and authorisation still run first, so an unauthenticated or unauthorised request gets `401`/`403` whatever version it asks for.

An endpoint supports v1 only unless it declares otherwise. To support additional versions, add `.WithApiVersions(1, 2)` next to the endpoint's other `.With...`/`.Produces...` calls. Two endpoints may share a path and HTTP method when they declare different versions: `Defra.WasteOrganisations.Api.Versioning.ApiVersionMatcherPolicy` picks the one for the requested version during routing, and a v1 request only ever sees v1 endpoints. The check itself lives in one middleware (`Defra.WasteOrganisations.Api.Versioning.ApiVersioningMiddleware`), registered straight after `app.UseAuthorization()`, and applies to every endpoint except `/health`, `/health/*`, `/openapi/*`, `/redoc` and `/redoc/*`. Routing's own answers are not versioned: an unknown path is `404` and a method no endpoint answers is `405`, whatever version is asked for. See [specs/0004-REGEN-167-implement-header-based-api-versioning.md](specs/0004-REGEN-167-implement-header-based-api-versioning.md) for the full design.

### API v2

v2 has three endpoints: `POST /organisations`, which creates an organisation in Postgres; `GET /organisations/{id}`, which reads one from Postgres and returns an `organisations` array with one item, or an empty `404` when no organisation has that id; and `POST /organisations/{id}/subsidiaries/{service}`, which links stored organisations to a parent organisation as its subsidiaries and returns `201`. The service is `rpd`, matched without regard to case; an unknown parent or service gets an empty `404`. A subsidiary already linked to the parent also gets `201`: with the same `joinerDate` its `status` is `UNCHANGED` and nothing is stored, and with another `joinerDate` its `status` is `UPDATED`, the stored record is ended and a new record is stored. A subsidiary that has another parent, or whose link would close a circle, gets `409`, which lists each such subsidiary with the `reason` `HAS_ANOTHER_PARENT` or `CIRCULAR_RELATIONSHIP`, and nothing in the request is stored. Send `Accept: application/vnd.defra.waste-organisations+json; version=2` to reach them. Without `version=2` the request is routed as v1: the v1 `GET /organisations/{id}` answers from MongoDB, and v1 has no `POST /organisations`, so a `POST /organisations` gets `405 Method Not Allowed` with `Allow: GET`, and a `POST` to the subsidiaries path gets an empty `404`. A version above 2 gets `406`. A `POST /organisations` whose Companies House number is already stored gets `409`, with the id of the existing organisation in `organisationId` and in the `Location` header; organisations without a Companies House number are not checked. Each address is sent and returned in the GDS address format: `addressLine1`, `addressLine2`, `townOrCity`, `county`, `postcode` and `countryIso`. The v2 OpenAPI document is at `/openapi/v2.json` (v1 stays at `/openapi/v1.json`). The ReDoc page at `/redoc/index.html` has a version dropdown that switches between the two documents, and `/redoc/index.html?spec=v2` opens it on v2. See [specs/0005-REGEN-141-create-an-organisation.md](specs/0005-REGEN-141-create-an-organisation.md) and [specs/0006-REGEN-140-retrieve-organisation-details-based-on-external-org-id.md](specs/0006-REGEN-140-retrieve-organisation-details-based-on-external-org-id.md) for the full design, and [specs/0007-MAV-42-store-and-return-organisation-addresses-in-gds-address-format.md](specs/0007-MAV-42-store-and-return-organisation-addresses-in-gds-address-format.md) for the address format, and [specs/0008-MAV-17-duplication-rules-when-trying-to-create-an-existing-organisation.md](specs/0008-MAV-17-duplication-rules-when-trying-to-create-an-existing-organisation.md) for the duplicate rule, and [specs/0010-MAV-18-add-subsidiaries-to-organisation.md](specs/0010-MAV-18-add-subsidiaries-to-organisation.md) for subsidiaries. The `traceId` in a v2 error body is the `trace.id` to search for in the CDP logs: it is the value of the `x-cdp-request-id` header that CDP adds to the request (see [specs/0011-MAV-18-return-the-cdp-request-id-as-traceid-in-v2-errors.md](specs/0011-MAV-18-return-the-cdp-request-id-as-traceid-in-v2-errors.md)).

## Tests

Tests with the `IntegrationTests` trait require additional local dependencies - either the API running in Docker, or the API running via .NET with Mongo, Postgres and Liquibase started in Docker. `ReDocPageTests` also opens the ReDoc page in headless Google Chrome through Playwright, so Chrome must be installed where the integration tests run (the GitHub runner image has it). It uses the installed browser; no `playwright install` is needed.

Running unit tests:

```bash
dotnet build tests/Api.Tests/Api.Tests.csproj
dotnet test --test-modules tests/Api.Tests/bin/Debug/net10.0/Api.Tests.dll --no-build
```

Running integration tests with dependencies:

```bash
docker compose up --build -d
dotnet build tests/Api.IntegrationTests/Api.IntegrationTests.csproj
dotnet test --test-modules tests/Api.IntegrationTests/bin/Debug/net10.0/Api.IntegrationTests.dll --no-build
```

The integration tests empty `subsidiary`, `organisation_address`, `organisation` and `address` at the start of each run, and only on the Compose database.

Running v1 API tests (with the API running in Docker):

```bash
dotnet build tests/Api.V1.Tests/Api.V1.Tests.csproj
dotnet test --test-modules tests/Api.V1.Tests/bin/Debug/net10.0/Api.V1.Tests.dll --no-build
```

The v1 API tests are black-box tests that pin the current behaviour of the v1 API. Changes to them or their snapshots need approval from the code owners. Run them after the integration tests, not at the same time: the integration tests clear the organisation data the v1 tests create.

Running all tests (with the integration-test dependencies available):

```bash
docker compose up --build -d
dotnet build
dotnet test --test-modules tests/Api.Tests/bin/Debug/net10.0/Api.Tests.dll --no-build
dotnet test --test-modules tests/Api.IntegrationTests/bin/Debug/net10.0/Api.IntegrationTests.dll --no-build
dotnet test --test-modules tests/Api.V1.Tests/bin/Debug/net10.0/Api.V1.Tests.dll --no-build
```

## Code quality

SonarQube cloud is configured and all Defra rules are mandated. 

See https://sonarcloud.io/project/overview?id=DEFRA_waste-organisations for project information.

## Dependency management

Dependabot is configured for ongoing dependency management.

See [dependabot.yml](.github/dependabot.yml) for group configuration.

## Build pipeline

- [Pull requests](.github/workflows/check-pull-request.yml)
  - Run all tests
  - Build Docker image
  - Check image with Trivy
  - Sonar
- [Publish](.github/workflows/publish.yml)
  - Merge PR to main
  - Build Docker image and publish to CDP
  - Publish the Liquibase changelog (`changelog/`) to CDP as a database migrations artefact, versioned with the image
  - Sonar

## CDP

Review CDP documentation and process for relevant portal operations.

## Branching and contributing

Work follows GitHub flow: every change is made on a branch named after its Jira story (`<ticket-id>-<slug>`), opened as a pull request titled `<ticket-id>: summary` (work with no Jira story takes no key), approved by two reviewers (repository ruleset) and squash-merged into `main`, which is always shippable. The pull request template asks for a "How to test" section so QA or another developer can verify the change without reading the code.

The rules every developer and AI coding tool follows come from two places. [AGENTS.md](AGENTS.md) is short: it holds this repo's profile (the gate, the test projects, the specs folder) and its most important constraints, and [doc/constraints.md](doc/constraints.md) holds the rest of what is particular to this repo. The shared rules, adapted from the DEFRA software development standards, and the skills live in the [Manage Account AI toolkit](https://github.com/DEFRA/waste-manage-account-ai-toolkit), which each developer installs once; its README gives the install command for Claude Code and for Codex. Claude Code prompts you to install it when you open this repo.

The toolkit's skills work in Claude Code and Codex:

- [spec-clarify](https://github.com/DEFRA/waste-manage-account-ai-toolkit/blob/main/skills/spec-clarify/README.md): turn a Jira story into a spec in `specs/`, the first step of every story; every spec has a Work breakdown, one pull request per slice
- [slice-deliver](https://github.com/DEFRA/waste-manage-account-ai-toolkit/blob/main/skills/slice-deliver/README.md): deliver one slice of a spec as a pull request ready for review
- [pr-preflight](https://github.com/DEFRA/waste-manage-account-ai-toolkit/blob/main/skills/pr-preflight/README.md): check your own pull request before asking for review
- [pr-review](https://github.com/DEFRA/waste-manage-account-ai-toolkit/blob/main/skills/pr-review/README.md): review a colleague's pull request against its story and these rules
- `commit`: commit with Conventional Commits messages

## Licence Information

THIS INFORMATION IS LICENSED UNDER THE CONDITIONS OF THE OPEN GOVERNMENT LICENCE found at:

http://www.nationalarchives.gov.uk/doc/open-government-licence/version/3

The following attribution statement must be cited in products and applications that use this information:

> Contains public sector information licensed under the Open Government Licence v3.0.

### About the licence

The Open Government Licence (OGL) was developed by the Controller of Her Majesty's Stationery Office (HMSO) to enable information providers in the public sector to license the use and re-use of their information under a common open licence.

It is designed to encourage use and re-use of information freely and flexibly, with only a few conditions.
