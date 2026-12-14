# TKKG Source: Restructuring Plan (knowledge back into the retriever)

**Version:** 1.0
**Status:** Accepted. User decisions D1–D6 are recorded in §10. The engineer implements as written.
**Changes in 1.0:**
- D1–D5 accepted as recommended.
- D6 changed: fail-early is kept, through `TkkgRetriever.initialize` called from `configureRetrievers`.
- `Snapshot/` is split into config, fetch, decode, episode building and loss guard modules.
- Warnings are printed once, by `initialize`.
- The memo helper is inlined in `TkkgRetriever`.
- Lnkto data fixes are recorded as a user follow-up.

**Supersedes:** plan v0.1, v0.2. **Depends on:** `tkkg_source_architecture.md` v0.2. Each migration step amends that document for the ADRs it touches (§6), and step 3b bumps it to v0.3.
**Scope:** `src/data_retriever`, `tests/data_retriever`. Unchanged: CLI (7 positional args), env var names, data source, `Retriever` type, and the Spotify/Deezer/Tidal paths.

---

## 1. Problem and principle

v0.2 made `Program.fs` the owner of the TKKG source: it read env vars, gated on content, loaded and checked the snapshot, and threaded it into three retrievers and one id source. On origin/main, `Program.fs` knew nothing about content. Target: the TKKG content module owns TKKG the way `DreiMetaDaten` owns DDF. Program's only TKKG contact is one `initialize` call.

| Concern | Owner | Precedent on origin/main |
|---|---|---|
| Data location, token, env vars, validation | `TkkgRetriever` composing `Retrievers/Tkkg/*` | `DreiMetaDaten` hard-codes its URLs |
| Mapping to `Audiobook`, source filters | `TkkgRetriever` | `DreiMetaDaten.retriever` applies `AudiobookFilter.applySourceFilters` itself |
| TKKG canonical ids | `TkkgWebsiteCanonicalIdSource`, fed by `TkkgRetriever.getSnapshot client` | `DmdCanonicalIdSource` fed by `DreiMetaDaten.getAllDdfAlbums client` |
| Dispatch by content | provider arm `| TkkgSpotifyId -> TkkgRetriever.retriever client s` | same arm |
| Composition, fail-early | `Program.configureRetrievers`, provider-agnostic apart from `initialize` | `configureRetrievers` |

### 1.1 origin/main facts (verified by the coordinator)

- `Amazon.fs`, `Apple.fs`: `| Constants.TkkgSpotifyId -> TkkgRetriever.retriever client s`.
- `YoutubeMusic.fs`: had no TKKG arm. The branch's arm, `ProviderId` guard and "DDF, DDFK & TKKG" text are **kept**. They match Amazon/Apple, and the text is now true.
- `TkkgWebsiteCanonicalIdSource.createCanonicalIdSource ()` returned `Ok (fun _ -> None)`.
- `DreiMetaDaten`'s `mutable cache` is rebuilt on every call and never hits. It shows intent only, not a working pattern.

---

## 2. Target structure

### 2.1 Files (compile order)

| File | Module (`...DataRetriever.`) | Responsibility | Kind |
|---|---|---|---|
| `Ids/ProviderUrlIds.fs` | `Ids.ProviderUrlIds` | URL → album id (generic). Apple accepts `/album/{id}` (D2) | P |
| `Retrievers/AudiobookFilter.fs` | unchanged | shared filter | P |
| `Retrievers/Tkkg/SnapshotConfig.fs` | `Retrievers.Tkkg.SnapshotConfig` | env settings (moved; `needsTkkgSnapshot` deleted) | P + env edge |
| `Retrievers/Tkkg/GitHubContents.fs` | `Retrievers.Tkkg.GitHubContents` | Contents API GET (moved, unchanged) | I/O |
| `Retrievers/Tkkg/TkkgSnapshot.fs` | `Retrievers.Tkkg.TkkgSnapshot` | wire `TkkgRecord`, `decode` (shape + record-level drops) | P |
| `Retrievers/Tkkg/TkkgEpisodes.fs` | `Retrievers.Tkkg.TkkgEpisodes` | `TkkgEpisode`, `build`: link checks, conflicts, warnings, counts | P |
| `Retrievers/Tkkg/LossGuard.fs` | `Retrievers.Tkkg.LossGuard` | `LossLimits`, `defaultLimits`, `check` | P |
| `Retrievers/TkkgRetriever.fs` | `Retrievers.TkkgRetriever` | composes the above; memo; `initialize`; `retriever` | I/O edge + P core |
| `Retrievers/Amazon.fs`, `Apple.fs` | | = origin/main + rename | |
| `Retrievers/YoutubeMusic.fs` | | origin/main + TKKG arm + guard + text | |
| `Metadata/TkkgWebsiteCanonicalIdSource.fs` | | `toCanonicalId`, `createCanonicalIdSource client` | P + memo read |
| `Program.fs` | | origin/main + rename + §3 | edge |

### 2.2 Signatures

```fsharp
// Tkkg/SnapshotConfig.fs
val load            : (string -> string option) -> Result<GitHubSource, string list>   // unchanged
val fromEnvironment : unit -> Result<GitHubSource, string list>                        // load (Environment.GetEnvironmentVariable >> Option.ofObj)

// Tkkg/GitHubContents.fs: unchanged
val fetchRecordsFile : HttpClient -> GitHubSource -> Task<Result<string, string>>

// Tkkg/TkkgSnapshot.fs
type TkkgRecord = { ... }                                                    // wire shape, unchanged
type Decoded = { Records: TkkgRecord list; EntryCount: int; Dropped: string list }   // Dropped = one warning per dropped entry
val decode : string -> Result<Decoded, string list>                          // Error = invalid JSON / not an array only

// Tkkg/TkkgEpisodes.fs
type ProviderAlbum = { Id: string; Url: string }
type TkkgEpisode   = { Number: int; Title: string; Description: string
                       Albums: Map<ProviderUrlIds.ProviderKind, ProviderAlbum> }    // usable links only
type LinkCounts    = { NonNull: int; Usable: int; Dropped: int }
type Built         = { Episodes: TkkgEpisode list; Warnings: string list
                       Links: Map<ProviderUrlIds.ProviderKind, LinkCounts> }
val build : TkkgRecord list -> Built

// Tkkg/LossGuard.fs
type LossLimits = { LinksAbsolute: int; LinksPercent: int; RecordsAbsolute: int; RecordsPercent: int }
val defaultLimits : LossLimits                                // { 5; 5; 3; 5 } (D1a)
val check : LossLimits -> Decoded -> Built -> Result<unit, string list>

// TkkgRetriever.fs
type Loaded = { Episodes: TkkgEpisode list; Warnings: string list }
val createPredefinedTkkgArtist : string -> Intermediate.Artist                     // unchanged
val providerKindOf : string -> Result<ProviderKind, string>                         // StringComparison.InvariantCultureIgnoreCase
val retrieveFrom   : ProviderKind -> TkkgEpisode list -> Inputs.Source
                     -> Intermediate.Artist * Outputs.Audiobook list               // pure; filters applied here (D3)
val loadWith       : (string -> string option) -> HttpClient -> Task<Result<Loaded, string>>
                     // config -> fetch -> decode -> build -> check; body in task { try ... with ex -> Error };
                     // never throws or faults; string-list errors joined with Environment.NewLine
val memoByClient   : (HttpClient -> Task<'a>) -> (HttpClient -> Task<'a>)
                     // ConcurrentDictionary<HttpClient, Lazy<Task<'a>>>.GetOrAdd(c, fun c -> lazy (f c)).Value
val getSnapshot    : HttpClient -> Task<Result<Loaded, string>>                    // memoByClient (loadWith envLookup)
val initialize     : HttpClient -> Task<Result<unit, string>>
                     // getSnapshot, then on Ok print each warning once via AnsiConsole.MarkupLineInterpolated
val retriever      : HttpClient -> Inputs.Source -> Task<Result<Intermediate.Artist * Outputs.Audiobook list, string>>
                     // kind <- providerKindOf; loaded <- getSnapshot; Ok (retrieveFrom kind loaded.Episodes s)

// Metadata/TkkgWebsiteCanonicalIdSource.fs
val toCanonicalId : TkkgEpisode list -> CanonicalIdMatcher      // Map built once, then fun input -> Map.tryFind
val createCanonicalIdSource : HttpClient -> Task<Result<CanonicalIdMatcher, string>>
                     // TkkgRetriever.getSnapshot client |> TaskResult.map (fun l -> toCanonicalId l.Episodes)
```

### 2.3 Load, cache, warnings

- **One load per run.** `initialize` fills the memo before any provider call. The retrievers and the canonical source read the memo. If a retriever runs without `initialize` (tests, future callers), `getSnapshot` loads on first use and nothing crashes. `Lazy` (ExecutionAndPublication) keeps concurrent first callers to one load.
- **No faulted task in the cache.** `loadWith` catches everything, so the memo only holds a completed `Result`. A cached `Error` is fine because there is no retry (TS-17).
- **Warnings are printed exactly once, by `initialize`.** That happens before the progress display starts. `getSnapshot`, `retriever` and `createCanonicalIdSource` never print. Warnings name the record number, the provider and the reason. They never contain a URL, a query (affiliate parameters) or the token.
- **Env.** Only `SnapshotConfig.fromEnvironment` reads `LINKFIRE_*`, and it is reached only through `TkkgRetriever`.

---

## 3. Program.fs afterwards

The file is origin/main plus the rename, plus exactly these changes (made once, in step 3b):

```fsharp
let configureRetrievers (client: HttpClient) (spotify: ...) (tidal: ...)
    : Task<Result<Map<string, Retrievers.Retrievers.Retriever>, string>> =
    taskResult {
        do! Retrievers.TkkgRetriever.initialize client
        return (* origin/main retriever array, unchanged *) |> Map.ofArray
    }

// main, at the place where origin/main binds retrievers (right after CLI parsing):
let! retrievers = configureRetrievers httpClient config.SpotifyConfig config.TidalConfig |> TaskResult.mapError List.singleton

// configureCanonicalIdSources:
Metadata.TkkgWebsiteCanonicalIdSource.createCanonicalIdSource client   // was ()
```

Deleted relative to the branch: `environmentLookup`, `loadTkkgRecordsWith`, `loadTkkgRecords`, `checkTkkgCanonicalIds`, `loadCheckThenRun`, the `tkkgNeeded` block, and the snapshot threading.

Control: the compiler enforces most of this. `Amazon/Apple/YoutubeMusic.retriever : HttpClient -> Source -> ...` and `createCanonicalIdSource : HttpClient -> ...` leave Program nothing TKKG-specific to pass. Review covers the rest with `git diff origin/main -- src/data_retriever/Program.fs src/data_retriever/Retrievers/Amazon.fs src/data_retriever/Retrievers/Apple.fs`: only the three changes above plus rename lines.

---

## 4. Live data and expected outcome

| # | Defect | Outcome (O2 + D2) |
|---|---|---|
| 130, 149, 166 apple | `music.apple.com/album/<id>` (no country code) | Accepted (D2) |
| 202 apple | `geo.itunes.apple.com/de/album/idid1245097655` | Apple link dropped |
| 151 spotify | user playlist URL | Spotify link dropped (matcher only) |
| 135 amazon | `music.amazon.de/search/...` | Amazon link dropped |
| 229 amazon | `music.amazon.com/artists/...` | Amazon link dropped |
| 218, 219 apple | same Apple id on two records; today hidden because the conflict check runs only when every URL extracts | Apple id dropped from both |

Expected: 5 warnings, 0 records dropped. Apple drops 3, Amazon 2, Spotify 1, all within the guards.

**Follow-up for the user (not code):** report 202, 151, 135, 229 and the 218/219 duplicate to lnkto for correction.

---

## 5. Bad-data policy (D1 = O2, D1a, D2)

- **`decode`** checks shape. Provider URL fields must be `string | null`. Record-level rules stay here: keys; `number`; `title`; `description`; `linkfire_url` https; `last_checked` format; and `last_checked` must be null when `linkfire_url` is null. A record that breaks one is dropped with a warning. A duplicate `number` drops every entry with that number (raw-number detection as in TS-26). `Error` is returned only for invalid JSON or a top level that is not an array.
- **`TkkgEpisodes.build`** checks each provider link: https (TS-06), allowed host and form (TS-27 for YouTube), and `extractId`. A bad link drops only that link. Conflicts (one id on two numbers) are computed over all extractable ids, regardless of other errors, and the id is dropped from every claiming episode.
- **`LossGuard.check`** (pure). Limit = `Math.Max(absolute, n * percent / 100)` (integer division). It fails:
  - for a provider with `NonNull >= 1`, when `Usable = 0` or `Dropped > Math.Max(5, NonNull * 5 / 100)`;
  - when `Decoded.Dropped.Length > Math.Max(3, EntryCount * 5 / 100)`.
- Transport, auth, config and file-level errors always fail.
- D2: `appleAlbumCandidate` gains `[| "album"; id |]`. `/album/{slug}/{id}` without a country code stays `None`, and so does `idid…`.

---

## 6. ADR changes in `tkkg_source_architecture.md` (applied in the step named)

| v0.2 item | New rule | Step |
|---|---|---|
| §5.1 env read only in Program | Read in `SnapshotConfig.fromEnvironment`, reached only through `TkkgRetriever` | 3b |
| TS-15 startup gate | **Kept in spirit.** `TkkgRetriever.initialize`, called by `configureRetrievers`, loads and validates before any provider call. A bad config or snapshot fails the run first, with exit 1 and no files. **Changed:** no content gate (`needsTkkgSnapshot` deleted). Every run needs the TKKG settings and makes the GET, even without TKKG content. User accepted this and may revisit | 3b |
| TS-16 load once in Program | Loaded once into the memo in `TkkgRetriever`; Program holds no snapshot | 3b |
| §8.3/§9.2/§9.3/§15.4 `tkkg` parameters | Dropped | 3b |
| Conflict check in Program | Moved to `TkkgEpisodes.build`, computed unmasked | 4 |
| TS-07, TS-29 (user) filters in the arm | Superseded: filters in `TkkgRetriever.retrieveFrom` (D3, reopening intended) | 3b |
| TS-05 (user) any violation fails | Superseded: record-level drop plus loss guards (D1, reopening intended) | 5 |
| OQ-1 resolution "artist link fails loudly" | Superseded: link dropped with warning (D1, reopening intended) | 5 |
| TS-14 unextractable URL = error | Link dropped with warning | 5 |
| TS-19 conflict fails | Id dropped from all claimants with warning | 5 |
| TS-06, TS-27 | Rules kept; checked in `build`; effect = link drop | 5 |
| TS-26 duplicate numbers | Detection kept; effect = drop all entries with that number | 5 |
| TS-30 refers to TS-19 | Refers to the new conflict rule | 5 |
| TS-25 Apple country code | Amended: also `/album/{id}` | 1 |
| §3.1 `Snapshot/` | `Retrievers/Tkkg/`, split per §2.1 | 2, 4 |
| New: TKKG loss guards | §5 limits | 5 |
| Glossary | *snapshot* = the lnkto records file as read; *episode* = one validated TKKG record with its usable provider albums | 4 |
| TS-01–04, 08–13, 17, 18, 20–24, 28, 31–34; §4 GitHub read; §16 deployment | Unchanged | — |

---

## 7. Tests and acceptance

| File | Content |
|---|---|
| `Tests.fs` | Back to origin/main (`initRequiredCanonicalIdSources` only) |
| `SnapshotConfigTests.fs` | Namespace update; `needsTkkgSnapshot` tests deleted |
| `GitHubContentsTests.fs`, `AudiobookFilterTests.fs` | Namespace update / unchanged |
| `ProviderUrlIdsTests.fs` | `/album/{id}` accepted; no-country-code slug form `None`; `idid…` `None` |
| `TkkgSnapshotTests.fs` | Record-level drops with warnings; duplicate numbers; file-level errors |
| `TkkgEpisodesTests.fs` (new) | The 8 live defects as a table (drops, warnings, counts); conflict found while other records are bad; warnings contain no URL |
| `LossGuardTests.fs` (new) | Each guard at and one above its limit; `Usable = 0`; provider with `NonNull = 0` is ignored |
| `TkkgRetrieverTests.fs` | `retrieveFrom` per kind including filters; `providerKindOf` (`"Amazon"`, `"apple"`, unknown); `loadWith` with a fake handler and a lookup: missing settings means no HTTP call, a throwing handler gives `Error`, errors are joined; `memoByClient`: counting fake, 3 concurrent callers give 1 call, another client gives a new call |
| `TkkgWebsiteCanonicalIdSourceTests.fs` | `toCanonicalId` over episodes; snapshot-input tests deleted |

Rule: no test calls `getSnapshot`, `initialize`, `retriever` or `createCanonicalIdSource`, because they read the process env and the shared memo.

Acceptance (step 3b review and the step 6 smoke run):
1. The §3 diff check passes.
2. Missing env var or bad token: the error is shown **before any Spotify/Deezer/Tidal call**, exit code 1, no output files.
3. A guard breach behaves the same as (2).
4. With live data: 5 warnings printed once, before the progress display, with no URL in any of them.
5. `providerKindOf` is case-insensitive.
6. `loadWith`, `getSnapshot` and `initialize` never throw or fault.
7. TKKG item counts per provider match §4.

---

## 8. Migration (one commit each; each builds, passes tests, and carries its §6 ADR edits)

1. **D2:** Apple `/album/{id}` in `ProviderUrlIds`, with tests.
2. **Move `Snapshot/` to `Retrievers/Tkkg/`** (`git mv`, namespaces, fsproj). Update the `Snapshot.TkkgSnapshot.TkkgRecord` references in `Amazon`/`Apple`/`YoutubeMusic`, the `open`s in `TkkgRetriever` and `TkkgWebsiteCanonicalIdSource`, the `Snapshot.` prefixes in Program, and the test `open`s. No behaviour change.
3. **a. Add self-loading, unused, on the `TkkgRecord` model with today's strict semantics.** Add `fromEnvironment`, `memoByClient`, `loadWith`, `getSnapshot`, `initialize`, `providerKindOf`, `retrieveFrom` (today's `retrieve` + filters) and `retriever client s`, with tests.
   **b. Switch and restore Program (the only Program commit).** Arms become `TkkgRetriever.retriever client s`, and the `tkkg` parameters go. `createCanonicalIdSource client` builds from `getSnapshot` via today's `buildMatcher`. Program.fs = origin/main + rename + §3. Delete `needsTkkgSnapshot` and the old Program tests. Arch doc becomes v0.3.
4. **Boundary, strict.** Split out `TkkgEpisodes.build` and `LossGuard` (with all-zero limits = today's strictness). `retrieveFrom` and `toCanonicalId` switch to episodes; `buildMatcher` is removed. Touches only `Retrievers/Tkkg/*`, `TkkgRetriever`, `TkkgWebsiteCanonicalIdSource` and their tests.
5. **Policy O2.** Move the URL checks from `decode` to `build`, add record-level drops in `decode`, set `defaultLimits`, and add the warning print in `initialize`.
6. **Smoke run** with a real token against the §7 acceptance list.

Live data fails at `initialize` until step 5. This is loud and expected.

---

## 9. Risks

| # | Risk | Mitigation |
|---|---|---|
| R1 | Every run, including DDF-only runs, needs the TKKG settings and depends on GitHub availability | Accepted by the user (D6); revisit later. Clear config error names the missing variable |
| R2 | The memo is process-global | Tests use `loadWith`/`memoByClient` with fakes only (§7 rule) |
| R3 | O2 hides data loss | Loss guards; one warning per drop; user follow-up with lnkto (§4) |
| R4 | Guard thresholds tuned on today's data | Constants in `LossGuard.defaultLimits`; cheap to change |
| R5 | A second `initialize` call would print the warnings again | Resolved after QA: `initialize` is memoised per client, so a second call prints nothing |

---

## 10. Decisions (user, final)

| ID | Decision |
|---|---|
| D1 | O2: skip with warning, plus loss guards. Reopening TS-05 and OQ-1 intended |
| D1a | Provider with 0 usable links fails; provider dropped links > max(5, 5 %) fails; dropped records > max(3, 5 %) fails |
| D2 | Accept Apple `music.apple.com/album/{id}` without a country code; the slug form stays rejected |
| D3 | Source filters inside `TkkgRetriever`, like `DreiMetaDaten`. Reopening TS-07 and TS-29 intended |
| D4 | One cached load per run, kept simple (`ConcurrentDictionary` + `Lazy`, inline in `TkkgRetriever`) |
| D5 | `Snapshot/` moves to `Retrievers/Tkkg/`, split into config, fetch, decode, episodes, guard; `TkkgRetriever` composes them |
| D6 | Fail-early kept via `TkkgRetriever.initialize` in `configureRetrievers`; no content gate; every run loads |
| Follow-up | User reports 202, 151, 135, 229 and 218/219 to lnkto |
