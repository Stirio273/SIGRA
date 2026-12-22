# SIGRA — Agent Reference (Source of Truth)

> **Scope:** this file documents the **Backend only** (`App/Backend/SIGRA`). The Frontend is a separate project and is out of scope.
> **Repo root / git root:** `App/Backend/SIGRA` (branch `main`).
> **Audience:** any AI agent or new developer working in this codebase. Treat this file as authoritative; if code and this file disagree, **the code wins** — but update this file in the same change.

---

## 1. What SIGRA is

SIGRA automates the management of customer complaints and requests for an **L2 Support team**. It replaces manual email triage and Excel-based tracking with automatic ticket creation, SLA monitoring, and real-time reporting.

Core capabilities:

- **IMAP/Gmail ingestion** → tickets created automatically from incoming mail (`ImapPollingService` → `ImapMailService` → `TicketService`)
- **Ticket lifecycle** with a domain state machine, SLA computation over business hours, and alerts (`Domain/Rules`, `Hangfire`)
- **AI assistant** for technicians — RAG over uploaded documentation + resolved tickets, served by Mistral (`Services/AISupportOrchestrator.cs`)
- **Knowledge base** of uploaded documents, chunked and embedded into pgvector (`DocumentEmbeddingIndexer`)
- **Reporting** — weekly PDF reports rendered with Playwright + ScottPlot

---

## 2. Stack

| Aspect | Value |
|---|---|
| Language | C# / .NET **10.0** (`net10.0`) |
| Framework | ASP.NET Core Web API (minimal hosting, **top-level statements** in `Program.cs` — there is **no** `Startup.cs`) |
| ORM | EF Core 10 + Npgsql (PostgreSQL) + **Pgvector** |
| DB | PostgreSQL with `vector` and `unaccent` extensions, French full-text search (`to_tsvector('french', ...)`) |
| Background jobs | Hangfire (PostgreSQL storage) |
| Realtime | SignalR (`/hubs/notifications`) |
| Auth | JWT Bearer (`Microsoft.AspNetCore.Authentication.JwtBearer`), local passwords hashed with PBKDF2-SHA512, roles `Administrateur` / `Technicien` / `Consultant` |
| LLM | Mistral (`MistralGenerationClient`), legacy Ollama client still present |
| Embeddings | External HTTP microservice (`bge-m3`, 1024 dims) via typed `HttpClient` |
| PDF | Playwright (Chromium) + RazorLight + ScottPlot |
| Mail | MailKit (IMAP + SMTP) |
| Docs parsing | `DocumentFormat.OpenXml` (.docx), plain text, **Pandoc** (`.rst`) |

### Project files

- `SIGRA.csproj` — the **only** project file. There is **no `.sln`**.
- `SIGRA.sql` — **authoritative database schema** (20 KB, hand-maintained). See §11.
- `efcore.bat` — EF reverse-scaffolding script against the live DB. See §11.
- `appsettings.json` / `appsettings.Development.json` — configuration (§9).
- `SIGRA.http` — minimal HTTP scratch file (only references `weatherforecast`).
- `README.md` — 2-line project description.
- `GMailOAuth2.md` — copy-pasted Google OAuth doc (not project-specific; ignore).
- `.kilo/` — Kilo agent-manager config + worktrees. **Not part of the app.**

### No solution-wide tooling

There is **no** `.editorconfig`, no `Directory.Build.props`, no `Directory.Packages.props` (no central package management), no `Dockerfile`, no `docker-compose.yml`, and **no CI workflow**.

---

## 3. Build & run

```powershell
# build (from the repo root)
dotnet build

# run (dev profile)
dotnet run
```

- The dev profile listens on `http://localhost:5207` and `https://localhost:7124` (`Properties/launchSettings.json`).
- Swagger UI is exposed **in Development only** at `/openapi/v1.json` + `/swagger`.
- CORS policy `"sigra-client"` allows `http://localhost:5173` (the Frontend dev server), any header/method, with credentials.
- `SIGRA.http` and the `dotnet dev-certs` trust step are the usual dev-loop companions.

### External prerequisites (not managed by the app)

| Prerequisite | Needed for | Failure symptom |
|---|---|---|
| PostgreSQL with `vector` + `unaccent` | everything | DbContext fails at startup |
| **Pandoc** on `PATH` | `.rst` document extraction | 422 `"Pandoc is not installed or not available on PATH."` |
| Playwright Chromium | PDF report generation | report generation fails |
| Embedding microservice (`localhost:11434`/`8001`) | document indexing | indexing throws |
| Mistral API key | AI assistant | AI endpoints fail |
| IMAP credentials | mail ingestion | polling logs errors |

> `Microsoft.Playwright.MSTest` is referenced in the csproj but **no test project, test class, or `[TestMethod]` exists anywhere**. It is a leftover that needlessly pulls the whole MSTest platform into the publish output. Do not treat it as a test setup.

### Build gotcha

If the app is running, `bin\Debug\net10.0\SIGRA.exe` and `SIGRA.dll` are locked and the build emits `MSB3061`/`MSB3026`/`MSB3027` errors while copying the apphost. The C# compile itself still succeeds. Stop the running process before building:

```powershell
Get-Process -Name SIGRA -ErrorAction SilentlyContinue | Stop-Process -Force
```

---

## 4. Architecture & folder layout

```
SIGRA/
├── Program.cs                    # Minimal hosting: DI, auth, middleware pipeline
├── SIGRA.csproj
├── SIGRA.sql                     # Authoritative schema (SQL-first)
├── efcore.bat                    # EF reverse-scaffolding
├── appsettings*.json
├── Controllers/                  # 18 controllers + API/DTO.cs + Helper/FileHelper.cs
│   └── API/DTO.cs                # Request/Response records, PagedRequest/PagedResult
├── Services/                     # ~95 files: services, interfaces, extractors, clients
│   ├── BackgroundServices/       # ImapPollingService, ReportBackgroundService
│   ├── Handlers/                 # Domain event handlers + dispatcher
│   ├── Helper/                   # Static-ish helpers (Email, HTML/plain-text cleaners)
│   ├── Providers/                # HolidayProvider, GmailIdentityProvider, TicketContextProvider
│   └── DTO.cs                    # Report DTOs + AppDocumentDto (global namespace!)
├── Data/
│   ├── AppDbContext.cs           # 828 lines, fluent-only OnModelCreating
│   ├── Enums/                    # TicketStatus, TicketAction, RootCauseConfidence, OAuthProvider
│   ├── Models/                   # EF entities (partial classes)
│   │   └── Extensions/           # X.Extensions.cs — entity behaviour
│   └── Repositories/             # IXxxRepository + XxxRepository pairs
├── Domain/
│   ├── Result.cs                 # Result + ErrorType + ToHttpResult()
│   ├── TicketEvent.cs            # Domain event records
│   ├── TicketStatusTransitions.cs# State machine table
│   ├── TicketActionPolicy.cs     # Role-based action availability
│   ├── AIsupport/                # AI request/response/context contracts
│   ├── Exceptions/               # NotFoundException, ValidationException
│   ├── Options/                  # IOptions<T> payloads
│   └── Rules/                    # SLA alert rules
├── Middleware/                   # ExceptionHandlingMiddleware
├── Hubs/NotificationHub.cs       # SignalR
├── Views/                        # WeeklyReportViewModel (Model.cs) + mapper
├── wwwroot/report-templates/     # RazorLight HTML templates + chart-theme.json
└── publish/                      # build output, git-ignored
```

### Dependency direction (observed, not enforced)

```
Controllers ──► Services ──► Repositories ──► AppDbContext ──► Data.Models
     │              │                                                 ▲
     │              ├──► Domain (Result, Rules, Events, Options) ──────┘
     │              └──► Domain.AIsupport
     └────────────────────────────────────────────────────────────────┘
```

**Known leaks (do not "fix" casually — they are load-bearing for the current DI graph):**

- `Services/` and `Data/Repositories/` reference `SIGRA.Controllers` to get DTOs (`using SIGRA.Controllers;`). This is why `AppDocumentService` imports `SIGRA.Controllers` for `PagedRequest`/`PagedResult<T>`.
- `Domain/Result.cs` imports `Microsoft.AspNetCore.Mvc` (it returns `IActionResult` from `ToHttpResult()`).
- `Domain/Rules/ITicketAlertRule.cs` takes `AppDbContext` in its signature.
- `Data/Enums` lives under `Data`, not `Domain`.

---

## 5. Naming & language policy

**This is the single most important convention to respect.**

| Layer | Language | Examples |
|---|---|---|
| Domain entities & business fields | **French** | `IdApplication`, `NomFichier`, `Contenu`, `Titre`, `Libelle`, `NumeroTicket`, `DureeSla`, `DateCloture`, `Criticite`, `Reassignation`, `JoursFerie` |
| Technical infrastructure | **English** | `ServiceAccountToken`, `DocumentEmbeddingIndexer`, `TextExtractionService`, `IFileTextExtractor`, `EmbeddingServiceOptions`, `MistralGenerationClient` |
| Code, identifiers, comments, log messages | **English** for technical comments; **French** for business/domain comments and log messages | see below |
| API route segments | **English kebab-case** | `api/tickets`, `api/application-documents`, `api/classes-services`, `api/jours-feries` |

Comment/log language convention (observed consistently):

```csharp
// French — business/domain intent
// Filtre SQL LÉGER — réduit drastiquement le nombre de tickets
// Une règle en erreur ne doit JAMAIS bloquer les autres
_logger.LogInformation("Ticket {TicketId} réouvert par {UserId}. Motif: {Reason}", ...);

// English — technical/scaffolding intent
// Step 1: Remove HTML quote containers
```

**When adding code, name new domain fields in French to match the entity, and name new technical types in English to match the infrastructure.** Never mix the two inside one concept.

---

## 6. C# style rules (enforced by convention, not by tooling)

### Universal

- **File-scoped namespaces** — always `namespace SIGRA.Foo;` at the top. Block namespaces are used **nowhere**.
- **One primary type per file**, file name == type name. Known exceptions:
  - `Controllers/API/DTO.cs` and `Services/DTO.cs` — many DTO types per file
  - `Services/Handlers/IDomainEventHandler.cs` — interface + 3 handlers
  - `Services/UserAuthenticationService.cs`, `Services/Providers/HolidayProvider.cs`, `Services/WeeklyReportHtmlBuilder.cs`, `Services/TicketAIAssistantService.cs` — interface + implementation in one file
  - `Data/Models/Extensions/Ticket.Extensions.cs` — pluralized `X.Extensions.cs` suffix
- **`var` is dominant** for locals. Use an explicit type only when the nullability or exact type must be pinned.
- **Nullable is enabled** (`<Nullable>enable</Nullable>`).
- **Expression-bodied members** for small accessors and mappers.
- **Switch expressions** for enum/MIME mapping.
- **No XML doc comments** on public members (only one summary block in `DocumentEmbeddingIndexer`).
- **No comments unless the business intent is non-obvious.** The codebase is comment-light; match that.

### Modern C# used in this repo

| Feature | Where |
|---|---|
| `required` members | `Domain/AIsupport/*`, `Views/Model.cs`, `AddAppDocumentForm`, `CloseTicketRequest` |
| `init` accessors | `PagedResult<T>`, AI contracts, `Views/Model.cs` |
| `record` (positional) | All request/response contracts, domain events, `TransitionRule` |
| Collection expressions `[...]` | `WeatherForecastController`, `IKnowledgeDocumentStore` |
| Raw string literals `"""` | `EmailService`, `IKnowledgeDocumentStore` |
| Primary constructors on classes | **not used** — all classes use explicit constructors |
| `record struct` | **not used** |

### Nullability

- Entities: `public string Libelle { get; set; } = null!;`
- DTOs: `public string Justification { get; set; } = default!;`

Match the local pattern; don't unify them arbitrarily.

### `partial` classes

- Every EF entity is `public partial class` (31 occurrences). Extra behaviour goes in `Data/Models/Extensions/X.Extensions.cs`.
- `AppDbContext` is `partial` to host the `OnModelCreatingPartial` hook.
- `TicketContentSanitizer` is `sealed partial class`.

---

## 7. Controller conventions

```csharp
[ApiController]
[Route("api/applications")]
public class ApplicationsController : ControllerBase
{
    private readonly IApplicationService _applicationService;
    public ApplicationsController(IApplicationService applicationService) => _applicationService = applicationService;
```

- Base class is always `ControllerBase`. **There is no custom base controller.**
- Always `[ApiController]` + `[Route("api/...")]`. Route segments are kebab-case, plural, English.
- Constructor injection into `private readonly` fields. Both expression-bodied and block-bodied constructors exist; the expression-bodied one-liner is the newer style.
- **Actions always return `Task<IActionResult>`** and are `async` (one legacy exception: `WeatherForecastController.Get()`).
- Route constraints on ids: `{id:int}`, `{idApplication:int}`, `{technicianUserGuid:guid}`.

### Response shapes (canonical)

| Outcome | Pattern | Reference |
|---|---|---|
| Create | `CreatedAtAction(nameof(GetById), new { id = ... }, ToResponse(x))` | `ApplicationsController.cs:19` |
| Read one | `item is null ? NotFound() : Ok(ToResponse(item))` | `ApplicationsController.cs:26` |
| Read list | `Ok(items.Select(ToResponse))` | `ApplicationsController.cs:33` |
| Update/Delete | `ok ? NoContent() : NotFound()` | `ApplicationsController.cs:40,47` |
| Domain `Result` | `result.IsSuccess ? NoContent() : result.ToHttpResult()` | `TicketsController.cs:165` |
| Validation error | `BadRequest(new { message = "..." })` | `TicketsController.cs:194` |
| Conflict | `Conflict(new { message = ex.Message })` | `TicketsController.cs:56` |
| Unauthenticated | `Unauthorized()` | `TicketsController.cs:41` |
| File download | `return File(stream, contentType);` | `AppDocumentController.cs:113` |

**Entity → response mapping is always a private static mapper at the bottom of the controller**, using positional record construction:

```csharp
private static ApplicationResponse ToResponse(Application a) => new(
    a.IdApplication, a.Libelle, a.Actif, a.EstDeveloppeInterne, a.IdCs);
```

Controllers with several entity types get several mappers (`TicketsController.cs:314` `ToResponse`, `:343` `ToCommentaireResponse`).

### Current-user resolution (repeated inline — no shared helper)

```csharp
var username = User.Identity?.Name;
if (string.IsNullOrEmpty(username))
    return Unauthorized();
var currentUser = await _userAuthenticationService.GetAuthorizedUserAsync(username);
if (currentUser == null)
    return Unauthorized();
```

Copy this shape when an action needs the current user.

### Authentication & Authorization

Authentication is **JWT Bearer** (`Microsoft.AspNetCore.Authentication.JwtBearer`):

- `POST /api/authentication/login` (`[AllowAnonymous]`) accepts `{ email, motDePasse }` (email or `IdentifiantAd` as identifier) and returns `{ accessToken, expiresAt, userGuid, email, nom, prenom, role }`.
- `POST /api/authentication/change-password` lets the authenticated user update their own password.
- Tokens are signed with `Jwt:Key` (HS256) and validated against `Jwt:Issuer` / `Jwt:Audience`. Claims used: `sub` (user GUID), `email`, `name` (email, `User.Identity.Name`), `role` (role label), `id_utilisateur`.
- `IPasswordHasher` stores passwords as `$pbkdf2-sha512$100000$salt$hash` in `utilisateurs.mot_de_passe_hash`.
- SignalR accepts the JWT via `?access_token=` for `/hubs/notifications`.

`[Authorize]` appears on only **2 of 18** controllers. The global fallback policy in `Program.cs` requires an authenticated user with one of the three roles: `Administrateur`, `Technicien`, `Consultant`.

`[AllowAnonymous]` is used on `AuthenticationController` (login/public) and `GmailAuthController`.

---

## 8. Service & repository conventions

### Naming

- `IXxxService` / `XxxService`. Interface + implementation live in the **same file** for some services, in **separate files** for the larger ones (`ITicketService.cs` + `TicketService.cs`).
- Concrete-only services (no interface) exist for simple orchestrators: `TicketWorkflowService`, `TextExtractionService`, `AppDocumentService`, `DocumentEmbeddingIndexer`, `ImapMailService`, `WeeklyReportBuilder`.
- Repositories are strictly `IXxxRepository` / `XxxRepository` in `Data/Repositories/`, **one file per pair**, implementation is `public sealed class`.

### Async

- `Async` suffix is applied consistently: `CreateAsync`, `GetByIdAsync`, `GetAllAsync`, `SaveChangesAsync`, `EmbedAsync`, `GetCompletionAsync`, `IndexAsync`, `ExtractAsync`.
- Sync names are reserved for genuinely synchronous work (`ToResponse`, `BuildMessage`, `MapToMailInfo`).

### Cancellation tokens

Inconsistent by historical accident; follow the file you are editing:

- Repositories name it `ct` → `Task<Ticket?> GetFicheTicket(int idTicket, CancellationToken ct = default)`
- Services name it `cancellationToken` → `Task<Result> CloseAsync(int id, RootCauseConfidence causeConfidence, CancellationToken cancellationToken = default)`
- Some service methods have **no** CT parameter at all. When adding a new async service method, **add a `CancellationToken cancellationToken = default` parameter** and thread it through to EF (`ToListAsync(ct)`, `SaveChangesAsync(ct)`) and to `Task.Delay`.

### Return types

- `Task<Result>` when business rules can fail (`ITicketService`).
- `Task<bool>` for simple CRUD success/failure (`DeleteAsync`).
- Plain domain type when failure is impossible (`GetByIdAsync` returns `null`).
- `TextExtractionResult` for the extractor chain — a separate result type with `Ok(...)`/`Fail(...)` static factories (see §10).

### DI lifetimes (`Program.cs`)

| Lifetime | Used for |
|---|---|
| **Scoped** (default, ~90%) | all repositories, all CRUD services, `TextExtractionService`, `AppDocumentService`, `DocumentEmbeddingIndexer`, `DomainEventDispatcher` + handlers, `AiSupportOrchestrator`, `MistralGenerationClient`, `IUserAuthenticationService`, `IPasswordHasher`, `IJwtTokenService` |
| **Singleton** | `InMemoryKnowledgeDocumentStore`, `TicketContentSanitizer`, `WeeklyReportViewModelMapper`, `WeeklyReportHtmlBuilder`, `PlaywrightPdfGenerationService`, `ImapMailService`, `ImapSyncService`, `GmailIdentityProvider` |
| Typed `HttpClient` | `AddHttpClient<IEmbeddingService, HttpEmbeddingService>()` |
| Hosted service | `ImapPollingService`, `ReportBackgroundService` |

> `MistralGenerationClient` is registered **Scoped but takes an `HttpClient` in its constructor**, so it receives the *default unnamed* client and sets `BaseAddress`/`Timeout` manually. Copy that pattern only if you know why.

### Rule for new services

1. Create `Services/I<Xxx>Service.cs` + `Services/XxxService.cs` (or one file if small).
2. Register in `Program.cs` next to the related registrations, **Scoped** unless it holds no state.
3. Inject via constructor; never use service locators.

---

## 9. DTO conventions

**Three separate DTO locations — there is no `Dtos/` folder:**

| Location | Namespace | Contents |
|---|---|---|
| `Controllers/API/DTO.cs` | `SIGRA.Controllers` | API request/response records, `PagedRequest`, `PagedResult<T>`, `NotificationDto` |
| `Services/DTO.cs` | **global (no namespace!)** | report DTOs, `AppDocumentDto` |
| `Views/Model.cs` | **global (no namespace!)** | `WeeklyReportViewModel` |
| `Domain/AIsupport/*.cs` | `SIGRA.Domain.AIsupport` | AI contracts (`sealed class` + `required` + `init`) |

> Note the folder/namespace mismatch: `Controllers/API/DTO.cs` declares `namespace SIGRA.Controllers;`, not `SIGRA.Controllers.API`. Same pattern for `Services/BackgroundServices/*` → `SIGRA.Services`, `Data/Models/Extensions/*` → `SIGRA.Data.Models`.

### Naming

- `Create<Thing>Request`, `Update<Thing>Request`, `<Thing>Response`, `<Thing>Dto`, `<Thing>SearchRequest`.
- Positional `record` for API contracts:
  ```csharp
  public record CreateRoleRequest(string Libelle);
  public record TicketResponse(int IdTicket, string NumeroTicket, ...);
  ```
- `sealed class` + `required` + `init` for form/AI contracts:
  ```csharp
  public sealed class AddAppDocumentForm
  {
      public required List<IFormFile> Files { get; init; }
      public string? Title { get; init; }
      public required int IdApplication { get; init; }
  }
  ```
- Plain classes with `{ get; set; }` for paging and notification DTOs.

### Pagination (the canonical pattern)

`Controllers/API/DTO.cs`:

```csharp
public class PagedRequest
{
    private const int MaxPageSize = 100;
    public int PageNumber { get; set; } = 1;
    private int _pageSize = 20;
    public int PageSize
    {
        get => _pageSize;
        set => _pageSize = value > MaxPageSize ? MaxPageSize : value;
    }
}

public class PagedResult<T>
{
    public IReadOnlyList<T> Items { get; init; } = new List<T>();
    public int PageNumber { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages => (int)Math.Ceiling((double)TotalCount / PageSize);
}
```

Usage in a service — count first, then page:

```csharp
var totalCount = await query.CountAsync(cancellationToken);
var items = await query
    .OrderByDescending(d => d.Id)
    .Skip((pagination.PageNumber - 1) * pagination.PageSize)
    .Take(pagination.PageSize)
    .Select(d => new AppDocumentDto(...))
    .ToListAsync(cancellationToken);

return new PagedResult<AppDocumentDto> { Items = items, PageNumber = ..., PageSize = ..., TotalCount = totalCount };
```

**Always reuse `PagedRequest` / `PagedResult<T>` — do not invent another pagination shape.**

### Validation

DataAnnotations are used in **exactly one** place (`ReopenTicketDto`). Everything else is validated manually, via `Result`, or via a `Validate()` method on the DTO (e.g. `ReportQueryParameters.Validate()`).

- For new request DTOs, prefer explicit checks in the service returning `Result.Failure(...)` over sprinkling DataAnnotations.
- If you do use DataAnnotations, the error message text is **French**:
  ```csharp
  [Required, MinLength(10, ErrorMessage = "Le motif doit contenir au moins 10 caractères.")]
  ```

---

## 10. Data layer conventions

### `AppDbContext`

`Data/AppDbContext.cs` — `public partial class AppDbContext : DbContext`.

- DbSets declared as `public virtual DbSet<X> Xs { get; set; }`, one per line, blank line between.
- Configuration is **100% fluent API** inside `OnModelCreating`. **No DataAnnotations on entities.**
- The last line of `OnModelCreating` calls `partial void OnModelCreatingPartial(ModelBuilder modelBuilder);`.

### The fluent template (copy this shape)

```csharp
modelBuilder.Entity<Application>(entity =>
{
    entity.HasKey(e => e.IdApplication).HasName("applications_pkey");
    entity.ToTable("applications");
    entity.HasIndex(e => e.Actif, "idx_application_actif");
    entity.Property(e => e.IdApplication).HasColumnName("id_application");
    entity.Property(e => e.Libelle).HasMaxLength(150).HasColumnName("libelle");
    entity.HasOne(d => d.IdCsNavigation).WithMany(p => p.Applications)
        .HasForeignKey(d => d.IdCs)
        .OnDelete(DeleteBehavior.ClientSetNull)
        .HasConstraintName("applications_id_cs_fkey");
});
```

Rules implied by the template:

- PK/FK/index/constraint names are **explicit** and match the SQL schema (`HasName`, `HasConstraintName`).
- Columns are `snake_case` in the DB but **PascalCase in C#** → always `HasColumnName("...")`.
- Foreign keys use `DeleteBehavior.ClientSetNull`.
- PostgreSQL specifics present in the model: `HasPostgresEnum`, `HasPostgresExtension("vector"/"unaccent")`, `HasFilter("(… = true)")` for partial unique indexes, ivfflat vector indexes, `HasSequence`, and a computed `to_tsvector('french', contenu)` column.

### Entity model files

`Data/Models/<Entity>.cs`, one entity per file:

```csharp
namespace SIGRA.Data.Models;

public partial class Application
{
    public int IdApplication { get; set; }
    public string Libelle { get; set; } = null!;
    public bool Actif { get; set; }
    public int? IdCs { get; set; }
    public virtual ClassesService? IdCsNavigation { get; set; }
}
```

- Entities are `public partial class`.
- Reference navigation property naming: `Id<FK>Navigation`.
- Inverse collections: plural noun (`Tickets`, `Commentaires`, `EmailsSources`).
- Entity behaviour lives in `Data/Models/Extensions/X.Extensions.cs` (e.g. `Ticket.Extensions.cs` holds the whole ticket state machine and event collection).

### Enums

`Data/Enums/` — `TicketStatus` (New, Opened, Pending, Redirected, PendingReject, Solved, Closed, Rejected), `TicketAction` (Assign, Reassign, ChangeStatus, Transfer, Close, AskForReject, Reject, ModifyApplication), `RootCauseConfidence`, `OAuthProvider` (mapped to the PG enum `oauth_provider` via `o.MapEnum<OAuthProvider>("oauth_provider")`).

### Search filtering

Case-insensitive substring search is done with `ToLower()` on both sides — the established pattern in this codebase:

```csharp
var term = search.Trim().ToLower();
query = query.Where(d => d.NomFichier.ToLower().Contains(term));
```

Do **not** introduce `EF.Functions.ILike` unless you deliberately change the pattern everywhere.

---

## 11. Database workflow (important — SQL-first, no migrations)

- **There are no EF Migrations.** No `Migrations/` folder, no `HasData` seeds, no `Migrate()`/`EnsureCreated()` calls.
- **`SIGRA.sql` is the authoritative schema.** Change the schema there.
- The EF model is **reverse-scaffolded from the live database** with `efcore.bat`:
  ```bat
  dotnet ef dbcontext scaffold ^
    "Host=localhost;Port=5432;Database=sigra;Username=postgres;Password=…;" ^
    Npgsql.EntityFrameworkCore.PostgreSQL ^
    --output-dir Data/Models ^
    --context-dir Data ^
    --context AppDbContext ^
    --no-onconfiguring ^
    --force --no-build
  ```
- Scaffolding **overwrites** `Data/Models/*.cs` and `Data/AppDbContext.cs`. Anything hand-written in those files (partial extension parts are safe — they are separate files) will be lost. **Back up before running it.**
- Seeding is not done in code; role labels are hard-coded as string literals in queries (`"Administrateur"`, `"Technicien"`).

**When changing the schema:** update `SIGRA.sql`, apply it to the DB, re-scaffold, then re-apply the hand-written `OnModelCreating` refinements (constraints, ivfflat indexes, `to_tsvector` column, enums) that scaffolding cannot infer.

---

## 12. Domain layer

### `Result`

`Domain/Result.cs` — the domain error carrier:

```csharp
public enum ErrorType { NotFound, Conflict, Unprocessable, BadRequest }

public class Result
{
    public bool IsSuccess { get; private set; }
    public string? Error { get; private set; }
    public ErrorType? ErrorType { get; private set; }

    public static Result Success() => new(true, null, null);
    public static Result Failure(string error, ErrorType errorType) => new(false, error, errorType);

    public IActionResult ToHttpResult() => ErrorType switch { /* → IActionResult */ };
}
```

There is **no generic `Result<T>`**. Do not add one casually — it would ripple through every service signature.

### Domain events

`Domain/TicketEvent.cs` — `record` events: `TicketCreatedEvent`, `TicketReopenedEvent`, `TicketReassignedEvent`, `TicketClosedEvent`, `TicketPausedEvent`, `TicketResumedEvent`.

- Events are collected on the entity (`Ticket.Extensions.cs` → `private readonly List<object> _domainEvents`) and dispatched by `IDomainEventDispatcher` via **reflection** (`Services/Handlers/DomainEventDispatcher.cs:23-35` looks up `HandleAsync`).
- Handlers implement `IDomainEventHandler<TEvent>` and live in `Services/Handlers/`.
- **A rule in one handler must never block the others** — the dispatcher isolates failures.

### Ticket state machine

- `Domain/TicketStatusTransitions.cs` — a `Dictionary<TicketStatus, TransitionRule[]>` of allowed `(TicketAction → TicketStatus)` transitions, with `IsValidTransition(from, to)`.
- `Domain/TicketActionPolicy.cs` — `IsActionAvailable` / `GetAvailableActions`, role-aware (`"Administrateur"`, `"Technicien"`).
- Transitions are executed through the entity methods in `Data/Models/Extensions/Ticket.Extensions.cs` (`PasserStatutSuivant`, `Ouvrir`, `Cloturer`, `Reouvrir`, `ReassignTo`, `Transferer`, `ValiderRejet`, `AttendreRejet`).

**Adding a status or an action means touching:** `Data/Enums/TicketStatus.cs`, `Data/Enums/TicketAction.cs`, `Domain/TicketStatusTransitions.cs`, `Domain/TicketActionPolicy.cs`, and the entity extension methods.

### SLA alert rules

`Domain/Rules/` — `ITicketAlertRule` with `AlertType`, `GetCandidates(AppDbContext db)`, `ShouldTriggerAsync(ticket)`, `BuildMessage(ticket)`. Implementations: `WaitingTooLongRule`, `EscalatedTooLongRule`, `SlaThresholdRule`. Evaluated by `TicketAlertEvaluationService` (Hangfire, every 15 min, `[DisableConcurrentExecution]`).

### Options pattern

`Domain/Options/`, bound in `Program.cs` via `builder.Services.Configure<T>(builder.Configuration.GetSection("X"))`, consumed via `IOptions<T>` → `options.Value`.

| Options class | Section | Notes |
|---|---|---|
| `SMTPOptions` | `Smtp` | |
| `StorageOptions` | `Storage` | `BasePath` |
| `BusinessHoursOptions` | `BusinessHours` | daily slots + working days |
| `EmbeddingServiceOptions` | `EmbeddingService` | `BaseUrl`, `BatchSize`, `TimeoutSeconds` |
| `MistralOptions` | `MistralOptions` | ⚠ property is `MISTRAL_API_KEY` (SCREAMING_CASE) |
| `ReportScheduleOptions` | `ReportSchedule` | `SendDay` (`DayOfWeek` name), `SendTime` (`hh:mm:ss`, local time); consumed via `IOptionsMonitor<T>` |
| `JwtOptions` | `Jwt` | `Issuer`, `Audience`, `ExpirationMinutes`, `Key` (secret via user-secrets; ≥ 32 bytes) |
| `OllamaOptions` | — | ⚠ **never bound** in `Program.cs`; legacy |

---

## 13. AI / RAG subsystem

This is the most recently and most heavily developed area — read this before touching it.

### Request flow

```
POST /api/aisupport/{ticketId}/ask
  └─ AISupportController.Ask
       └─ IAIAssistantService.SuggestResponseAsync          (TicketAIAssistantService)
            ├─ ITicketContextProvider → TicketContext        (Services/Providers/TicketContextProvider.cs)
            └─ IAISupportOrchestrator.HandleRequestAsync     (Services/AISupportOrchestrator.cs)
                 ├─ IResolvedTicketKnowledgeRetriever.SearchResolvedTicketsAsync  (semantic, over resolved tickets)
                 ├─ IDocumentationKnowledgeRetriever.SearchDocumentationAsync      (semantic, over app documents)
                 ├─ IPromptBuilder.BuildSystemPrompt / BuildUserPrompt            (TicketPromptBuilder)
                 ├─ ILlmClient.GetCompletionAsync                                 (MistralGenerationClient)
                 ├─ IAIResponseParser.Parse                                       (JsonAiResponseParser)
                 └─ ISourceAttacher.Attach                                        (KnowledgeSourceAttacher)
```

`AiSupportOrchestrator.cs:36-48` is the canonical assembly point — the query is `"{ticket.Title} {ticket.Description}"`, filtered by application, excluding the current ticket, `TopK = 5`.

### Document ingestion pipeline

```
POST /api/application-documents      (multipart, multiple files)
  └─ AppDocumentController.AddDocument
       ├─ TextExtractionService.ExtractAsync(file)   → picks first matching IFileTextExtractor
       │    ├─ PlainTextExtractor   (.txt, .md)
       │    ├─ DocxTextExtractor    (.docx, OpenXML)
       │    └─ RstTextExtractor     (.rst, Pandoc: `pandoc -f rst -t plain` via stdin/stdout)
       ├─ IStorageService.UploadAsync(file, "application-documents")
       └─ AppDocumentService.AddApplicationDocument
            └─ DocumentEmbeddingIndexer.IndexAsync
                 ├─ IDocumentChunker.Chunk(content)   (ParagraphAwareTextChunker / SimpleTextChunker)
                 └─ IEmbeddingService.EmbedBatchAsync → AppDocumentChunk.Embedding (pgvector)
```

Rules for this pipeline:

- **Extraction must succeed before the file is stored.** Failed extraction → the file is *not* uploaded and no document row is created.
- `TextExtractionService` picks the **first** extractor whose `CanHandle(fileName, contentType)` returns true, and returns `TextExtractionResult.Fail($"Unsupported file type: {ext}")` when none match.
- Extractor failures are **caught and converted to `TextExtractionResult.Fail`**, never thrown.
- `RstTextExtractor` shells out to `pandoc`; if `pandoc` is missing it returns `Fail("Pandoc is not installed or not available on PATH.")`. It pipes the stream over **stdin/stdout — never write a temp file** (that reintroduces filesystem permission problems).
- `DocumentEmbeddingIndexer.IndexAsync` is **idempotent**: it deletes existing chunks before re-inserting. Safe to call on create or on content change.
- `DocumentEmbeddingIndexer` throws if the embedding service returns a different vector count than requested chunks — keep that guard.
- Chunking is done by `IDocumentChunker`; `SimpleTextChunker` and `ParagraphAwareTextChunker` both exist — the latter is registered.

---

## 14. Background processing, integrations, realtime

### Hangfire

```csharp
builder.Services.AddHangfire(config => config
    .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UsePostgreSqlStorage(o => o.UseNpgsqlConnection(builder.Configuration["ConnectionStrings:HangfireConnection"])));
builder.Services.AddHangfireServer();
```

- Recurring jobs are registered **from a DI scope at startup** (`Program.cs:207-217`), not via `[RecurringJob]` attributes.
- The dashboard is exposed **unconditionally** (`app.UseHangfireDashboard();` at `Program.cs:205`) — no auth, no environment guard. This is a known exposure; do not widen it.

### Hosted services

`Services/BackgroundServices/` — `BackgroundService` subclasses, `namespace SIGRA.Services` (not `.BackgroundServices`).

- `ImapPollingService` — sync loop; interval from `Imap:PollingIntervalMinutes` (default 5, values ≤ 0 fall back to 5). The value is re-read on every cycle and the wait is woken by `IConfiguration.GetReloadToken()`, so editing `appsettings.json` takes effect without a restart (measured from the last sync).
- `ReportBackgroundService` — weekly PDF, runs on `ReportSchedule:SendDay` at `ReportSchedule:SendTime` (default Monday 08:00, server local time; a config reload re-plans the pending wait without a restart; an invalid `SendTime` falls back to 08:00), resolves scoped services via `IServiceScopeFactory`, uses a unique constraint on `rapports` as an anti-duplicate guard.

### SignalR

- One hub: `Hubs/NotificationHub.cs`, mapped at `/hubs/notifications`, `[Authorize]`.
- On connect the user joins the group `user_{userId}`.
- Server→client via `IHubContext<NotificationHub>`; client method names: `"ReceiveNotification"`, `"ReceiveAlert"`.
- ⚠ `NotificationService.NotifyAlertAsync` sends to `user-{id}` (hyphen) while the hub joins `user_{id}` (underscore) — that alert group is never joined. Known bug; fix both sides together if you touch it.

### External integrations

| Integration | Class | Mechanism | Config |
|---|---|---|---|
| Mistral | `MistralGenerationClient` | `HttpClient`, `POST /chat/completions` with `response_format: json_object` | `MistralOptions` |
| Embeddings | `HttpEmbeddingService` | typed `HttpClient`, model `bge-m3`, 1024 dims, manual 2-retry loop | `EmbeddingServiceOptions` |
| Playwright PDF | `PlaywrightPdfGenerationService` | Chromium, `SetContentAsync` + wait for `window.chartsReady` | — |
| RazorLight HTML | `WeeklyReportHtmlBuilder` | `UseFileSystemProject(wwwroot/report-templates)` | — |
| IMAP | `ImapMailService` | MailKit `ImapClient`, provider presets | `Imap:*` |
| Gmail OAuth2 | `GmailIdentityProvider` | `IHttpClientFactory` → `oauth2.googleapis.com/token` | `Imap:GmailOAuth2:*` |
| SMTP | `EmailService` | MailKit `SmtpClient`, OAuth2 optional | `Smtp:*` |
| Token crypto | `TokenEncryptionService` | Data Protection, purpose `"GoogleOAuth2.Tokens.v1"` | — |

Two HTTP client styles coexist: constructor-injected `HttpClient` and `IHttpClientFactory.CreateClient()`. Prefer the typed-client registration (`AddHttpClient<TInterface, TImplementation>()`) for new integrations.

---

## 15. Logging & error handling

### Exception middleware

`Middleware/ExceptionHandlingMiddleware.cs`, registered **before** CORS/auth in `Program.cs`:

```csharp
app.UseMiddleware<ExceptionHandlingMiddleware>();
```

- `NotFoundException` → 404 `{ StatusCode, Message }`
- `ValidationException` → 400 `{ StatusCode, Message }`
- any other `Exception` → **500 with a generic message** (`"Une erreur interne est survenue"`); the detail is only logged, never returned.

**Never leak exception details to the client in a 500.** Use the domain `Result`/`ErrorType` mechanism for expected failures.

### Logging

- Constructor-injected `ILogger<TClass>` into a `private readonly` field — universal.
- Structured logging with named placeholders:
  ```csharp
  _logger.LogInformation("Ticket {TicketId} réouvert par {UserId}. Motif: {Reason}. Nouvelle deadline: {Deadline}",
      ticket.IdTicket, idAuteur, request.Reason, newResolutionDeadline);
  ```
- Pass the exception as the **first argument** to the logging method — never interpolate it into the message.
- Levels: `LogInformation` for flow, `LogWarning` for handled/expected failures, `LogError(ex, ...)` for unexpected.

### Error-shape inconsistency (three coexist — match the neighbourhood)

1. `Result.ToHttpResult()` → plain-text body
2. Middleware → `{ StatusCode, Message }`
3. Controllers → `{ message = "..." }`

---

## 16. Configuration & secrets

`appsettings.json` sections: `EmbeddingService`, `Storage`, `Smtp`, `BusinessHours`, `ReportSchedule`, `Jwt`, `Imap` (incl. `Imap:GmailOAuth2`), `Logging`, `AllowedHosts`.
`appsettings.Development.json` adds: `MistralOptions`, `OllamaOptions`.

**Not in the committed appsettings — supplied via user-secrets / environment:**

- `ConnectionStrings:DefaultConnection`
- `ConnectionStrings:HangfireConnection`
- `Imap:GmailOAuth2:ClientId` / `ClientSecret`
- `MistralOptions:MISTRAL_API_KEY`
- `Jwt:Key` (min. 32 bytes; app refuses to start if missing/too short)

**Rules:** never commit a secret; never log a secret; read secrets from `IConfiguration`/`IOptions`, never hard-code. The `UserSecretsId` is `ddb8a8ec-d3bb-4d6b-880c-40bd70b890c1` — use `dotnet user-secrets` for local secrets.

---

## 17. Testing

**There are no tests.** No test project, no test framework in use, no fixtures, no CI. `Microsoft.Playwright.MSTest` in the csproj is a leftover with no test code behind it.

Practical implications:

- **Verify changes by building** (`dotnet build`) — that is the only automated check available.
- A compile error is the most common failure mode; catch it before declaring done.
- Behavioural verification is manual (Swagger UI, or `dotnet run` + `SIGRA.http`).
- If you add the **first** test, prefer a separate test project (e.g. `SIGRA.Tests/`) with `WebApplicationFactory` for API-level tests, rather than retrofitting tests into the web project.

---

## 18. Git conventions

- Branch: `main`. Remote: `github.com:Stirio273/SIGRA`.
- **Commit message style: imperative mood, sentence case, no prefix/scope, no emoji, one line.**
  Observed examples:
  ```
  Add pagination to document knowledge base list
  Make document ingestion support 5 files at once
  Add warning in logs when AI response parsing failed
  Fix AI response format
  Add reassign actions
  Improve system prompt
  ```
- Merge commits from remote are used (`Merge branch 'main' of github.com:Stirio273/SIGRA`).
- **Never commit** without being asked. Before committing: `git status`, `git diff`, `git log --oneline -10`; stage only intended files.
- `bin/`, `obj/`, `publish/`, `.vs/`, `uploads/`, `*.user` are git-ignored (`.gitignore` is the stock Visual Studio one, 8.5 KB).

---

## 19. Known anomalies & gotchas

Read this before assuming the codebase is tidy — several of these are deliberate or load-bearing.

| # | Anomaly | Note |
|---|---|---|
| 1 | `Domain/Rules/SlaThresholdRule.Cs` — extension is `.Cs`, not `.cs` | Compiles fine, but **`**/*.cs` globs and some tooling will miss it.** Do not "fix" it casually. |
| 2 | `Services/DTO.cs` and `Views/Model.cs` have **no namespace** (global namespace) | Referencing their types from a namespaced file works but is inconsistent. |
| 3 | `Domain/Result.cs` imports `Microsoft.AspNetCore.Mvc` | Domain → ASP.NET coupling. Changing it means changing every `ToHttpResult()` call site. |
| 4 | `Services/` and `Data/Repositories/` depend on `SIGRA.Controllers` for DTOs | This is why services `using SIGRA.Controllers;` for `PagedRequest`/`PagedResult<T>`. |
| 5 | `Data/Enums/TicketCriticite.cs` and `Data/Models/TypesDemande.cs` (+ its commented-out repository) are unused | |
| 6 | `OllamaOptions` is never bound in `Program.cs`; `OllamaGenerationClient` is unregistered | Legacy path superseded by Mistral. |
| 7 | SignalR group name mismatch `user_{id}` vs `user-{id}` | Alerts never reach clients. |
| 8 | `app.UseHangfireDashboard()` is exposed unconditionally | No auth, no environment guard. |
| 9 | `MistralGenerationClient` is Scoped but consumes the default `HttpClient` | BaseAddress/timeout set manually in ctor. |
| 10 | `Services/BasicTicketContextAssistant.cs` is ~100 % commented-out code | Dead file. |
| 11 | `Microsoft.Playwright.MSTest` ships the whole MSTest platform into `publish/` for no reason | Could be removed from the csproj. |
| 12 | `Role` labels are hard-coded string literals (`"Administrateur"`, `"Technicien"`, `"Consultant"`) | No enum, no lookup table. |
| 13 | `Data/AppDbContext.cs` is 828 lines of hand-tuned fluent config | Re-scaffolding destroys the tuning — see §11. |
| 14 | Large blocks of commented-out code are left in place throughout | The codebase keeps alternatives commented rather than deleted. |

---

## 20. Working agreement for agents

### Before you change anything

1. Read the target file end-to-end. Match its existing style, not an idealised one.
2. Check the **whole pipeline** a change flows through, not just the file you were pointed at. (Example: adding a new document format means extractor + `Program.cs` registration + `FileHelper.GetContentType` + possibly the frontend contract.)
3. Search for existing implementations of the same concept and copy them rather than inventing a new shape.
4. French for domain nouns, English for technical nouns. Log messages: French for business events, English for technical detail.

### While you change it

- Add a `CancellationToken cancellationToken = default` to every new async service/repository method and thread it through.
- Reuse `PagedRequest` / `PagedResult<T>` for anything paginated.
- Use `Result` + `ErrorType` for expected failures; let unexpected exceptions bubble to `ExceptionHandlingMiddleware`.
- Do not add comments unless the business intent is non-obvious.
- Do not add a base controller, a generic `Result<T>`, a new pagination type, or a new logging abstraction — the existing shapes are the ones the rest of the code depends on.
- Do not add a NuGet package without checking it is not already present in the csproj.
- Keep secrets out of code and out of logs.

### Before you declare done

1. `dotnet build` → **0 errors**. (Stop the running app first if you hit file-lock errors.)
2. If you changed a public API, state the exact request/response contract change and who must adapt.
3. If you changed the DB schema, state whether `SIGRA.sql` and the EF model are in sync.
4. If you changed a DI registration, confirm the lifetime is still correct for the new usage.
5. Update **this file** if you changed a convention, added a folder, or altered a pipeline.

### Do not, without being asked

- Commit, push, or create a PR.
- Add test frameworks, CI, Docker, or an `.editorconfig` (none exist today — introducing them is a project-level decision).
- Run `efcore.bat` (it overwrites hand-written model code and needs the live DB).
- "Clean up" the anomalies in §19 — several are load-bearing.
