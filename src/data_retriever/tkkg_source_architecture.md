# TKKG Source: Snapshot-Based Retrieval — Architecture

**Version:** 0.3
**Status:** Contract for implementation. Decisions marked `[Accepted]` are the user's; `[Proposed]` are mine and bind the engineer unless the user objects; `[Open]` items are in §14.
**Changes in 0.3:** `tkkg_restructure_plan.md` v1.0 moves all TKKG knowledge out of `Program.fs` into `TkkgRetriever` and `Retrievers/Tkkg/*`. `Program.fs` is origin/main plus the rename, an `initialize` call in `configureRetrievers`, and `createCanonicalIdSource client` (§9.3). No content gate: every run loads the snapshot (TS-15 amended). Load memoised in `TkkgRetriever` (TS-16). Source filters inside `TkkgRetriever` (TS-07, TS-29 superseded, D3). Env read in `SnapshotConfig` (§5.1). The `tkkg` parameters are gone (§8.3, §9.2, §9.3, §15.4). Record checks split into `TkkgEpisodes.build` (links, conflicts, unmasked) and `LossGuard` (§3.1, §8, glossary §1.1). Bad-data policy O2 (D1, D1a): bad records and links are dropped with one warning each, printed once by `initialize`, and loss guards fail the run when too much is dropped (§4.2, §4.3, §7.2; TS-05, TS-14, TS-19, TS-26, TS-27 amended, TS-35 new, OQ-1 and OQ-5 resolved). QA follow-up: the guard also fails an empty or truncated file and a snapshot provider without stored links (§4.3, TS-35); cross-provider id collisions recorded as an accepted risk (TS-19, §8.2). Dropped-entry warnings name the 1-based array position (`entry #<n>`), link warnings the episode number (`record <n>`) (§4.2). Load errors start with `TKKG snapshot: `, and the warnings follow a `TKKG snapshot: <n> warnings` header; `initialize` is memoised, so a second call does not print again (§4.3, §5.2, §9.1, §11). `isHttpsUrl` lives in `ProviderUrlIds` (§7.1).
**Changes in 0.2:** token variable renamed to `LINKFIRE_DATA_RETRIEVAL` (TS-32, supersedes the token name in TS-02); 401/404 messages aligned with the consumer spec (§4.1); deployment wiring in the Albums workflow and the executable name (§16, TS-33, TS-34); OQ-5 added.
**Depends on:** lnkto `src/new_spec.md` v0.1 (§2 record schema, §2.1 providers, §2.2 stored-file validation, §3.1 invariants), lnkto `src/implementation_architecture.md` v0.1 (ADR-25, ADR-32).
**Scope:** `tools/src/data_retriever` only. Spotify, Deezer and Tidal API paths are not changed beyond the shared filter helper (§6).
**Working tree:** the tools repo has unrelated uncommitted changes. Touch only the files named here.

---

## 1. Context in one paragraph

Today `Retrievers/TkkgRetriever.fs` scrapes tkkg.de and resolves Linkfire links through Playwright, and it is called from `Retrievers/Amazon.fs:15` and `Retrievers/Apple.fs:15` for the TKKG content id. The `tkkg_website` canonical-ID source is a stub that always returns `None` (`Metadata/TkkgWebsiteCanonicalIdSource.fs`), so TKKG description merging produces nothing. The target: the TKKG source reads lnkto's records file (a read-only GitHub Contents API read), maps it to Amazon/Apple audiobooks, and the same records feed a real `tkkg_website` canonical-ID matcher.

### 1.1 Glossary (v0.3)

- *snapshot*: the lnkto records file as read (`TkkgSnapshot.decode` → `TkkgRecord list`).
- *episode*: one validated TKKG record with its usable provider albums only (`TkkgEpisodes.TkkgEpisode`). Retrievers and the canonical source work on episodes.

---

## 2. Data flow

### 2.1 Current

```
main: parse CLI -> read+parse input -> read+parse metadata -> validate input
  -> configureRetrievers  (Amazon/Apple TKKG = scrape tkkg.de + Playwright/Linkfire)
  -> operate (retrieve per source; Spotify/DDF filter; Deezer/Tidal filter inline)
  -> canonical sources (tkkg_website = stub, None)
  -> mergers -> write output JSON
```

### 2.2 Target

```
main: parse CLI -> read+parse input -> read+parse metadata -> validate input
  -> configureRetrievers:
       [S0 LOAD]   TkkgRetriever.initialize: env config -> GitHub Contents read -> decode -> TkkgEpisodes.build -> LossGuard.check  (I/O, once, memoised)
  -> operate:
       [S1 RETRIEVE]  Amazon/Apple/YouTube TKKG: TkkgRetriever.retriever reads the memo; pure map episodes -> Audiobook
       [S2 FILTER]    Amazon/Apple/YouTube TKKG: AudiobookFilter.applySourceFilters inside TkkgRetriever.retrieveFrom (D3)
                      Spotify/DDF: AudiobookFilter.applySourceFilters (moved, behaviour same)
                      Deezer/Tidal: unchanged inline filters
  -> [S3 ENRICH] canonical sources: tkkg_website = toCanonicalId(episodes from TkkgRetriever.getSnapshot client) (real)
  -> [S4 MERGE]  existing mergers (descriptions from TKKG output flow to other providers)
  -> [S5 WRITE]  unchanged
```

| Stage | Change | Where |
|-------|--------|-------|
| S0 Load | NEW | `TkkgRetriever.initialize`, composing `Retrievers/Tkkg/*`; called once from `Program.configureRetrievers` |
| S1 Retrieve | REWRITE (scraping replaced by pure mapping) | `Retrievers/TkkgRetriever.fs`; dispatch in `Amazon.fs`, `Apple.fs`, `YoutubeMusic.fs` (`TkkgRetriever.retriever client s`) |
| S2 Filter | Shared helper; new call for TKKG | `Retrievers/AudiobookFilter.fs` (NEW); `Spotify.fs`, `DreiMetaDaten.fs`, `TkkgRetriever.fs` |
| S3 Enrich | Stub replaced | `Metadata/TkkgWebsiteCanonicalIdSource.fs`, `createCanonicalIdSource client`; wiring in `Program.fs` `configureCanonicalIdSources` |
| S4 Merge | unchanged | `Merger/*` |
| S5 Write | unchanged | `Program.fs` `writeToOutputFiles` |

Ordering rule `[Accepted]` (D3, v0.3): S2 runs inside `TkkgRetriever.retrieveFrom`, as `DreiMetaDaten.retriever` filters DDF, before S3 and S4. The provider arms do not filter.

---

## 3. Module layout

### 3.1 New and changed modules (compile order)

Purity: **P** = pure, **I/O** = performs network or environment access.

| # | File | Module | Responsibility | Kind | Status |
|---|------|--------|----------------|------|--------|
| 1 | `Constants.fs` | `Constants` | Unchanged. `TkkgSpotifyId`, `TkkgShortname` reused | P | unchanged |
| 2 | `Ids/CanonicalId.fs` | `Ids.CanonicalId` | Unchanged | P | unchanged |
| 3 | `Ids/ProviderUrlIds.fs` | `Ids.ProviderUrlIds` | `ProviderKind`, `extractId`, `isHttpsUrl` (§7) | P | NEW |
| 4 | `Retrievers/RetrieverIds.fs` | | Unchanged | P | unchanged |
| 5 | `Retrievers/Retrievers.fs` | `Retrievers.Retrievers` | Unchanged (`Retriever` type) | P | unchanged |
| 6 | `Retrievers/AudiobookFilter.fs` | `Retrievers.AudiobookFilter` | Shared filter helper (§6) | P | NEW |
| 7 | `Retrievers/DreiMetaDaten.fs` | | Drop local `filterItems`; call shared helper | P/I/O (existing) | changed |
| 8 | `Retrievers/Tkkg/SnapshotConfig.fs` | `Retrievers.Tkkg.SnapshotConfig` | Env-var config parse and `SecretToken` (§5) | P | NEW |
| 9 | `Retrievers/Tkkg/GitHubContents.fs` | `Retrievers.Tkkg.GitHubContents` | Contents API GET, base64 decode (§4.1) | I/O (thin) | NEW |
| 10 | `Retrievers/Tkkg/TkkgSnapshot.fs` | `Retrievers.Tkkg.TkkgSnapshot` | `TkkgRecord`, `Decoded`, `decode` with record-level drops (§4.2), `providerUrl` accessor | P | NEW |
| 10a | `Retrievers/Tkkg/TkkgEpisodes.fs` | `Retrievers.Tkkg.TkkgEpisodes` | `TkkgEpisode`, `build`: per-link checks, id conflicts over all extractable ids, warnings, `LinkCounts` per provider (v0.3) | P | NEW |
| 10b | `Retrievers/Tkkg/LossGuard.fs` | `Retrievers.Tkkg.LossGuard` | `LossLimits`, `defaultLimits`, `check` on dropped links and records (v0.3) | P | NEW |
| 11 | `Retrievers/TkkgRetriever.fs` | `Retrievers.TkkgRetriever` | Owns the TKKG source: memoised load (`getSnapshot`, `initialize`), pure record → Audiobook mapping with filters (`retrieveFrom`), `retriever client s`; `createPredefinedTkkgArtist` kept | I/O edge + P core | REWRITTEN (scraper removed) |
| 12 | `Retrievers/Amazon.fs` | | origin/main arm `TkkgRetriever.retriever client s`; no `tkkg` parameter (v0.3) | P/I/O (existing) | rename only |
| 13 | `Retrievers/Apple.fs` | | Same as Amazon | P/I/O (existing) | rename only |
| 14 | `Retrievers/YoutubeMusic.fs`, `Spotify.fs`, `SpotifyEx.fs`, `Deezer.fs`, `Tidal.fs` | | Spotify: drop local `filterItems`, use shared helper. Others unchanged | | Spotify changed |
| 15 | `Metadata/CanonicalIdSource.fs` | | Unchanged | P | unchanged |
| 16 | `Metadata/DmdCanonicalIdSource.fs` | | Unchanged | | unchanged |
| 17 | `Metadata/TkkgWebsiteCanonicalIdSource.fs` | `Metadata.TkkgWebsiteCanonicalIdSource` | Real matcher over episodes (§8). Identifier `"tkkg_website"` unchanged | P + memo read | REWRITTEN (stub removed) |
| 18 | `Extractors/DdfCoverImages.fs`, `Merger/MetadataMerger.fs`, `Merger/Metadata.fs`, `Cli.fs` | | Unchanged | | unchanged |
| 19 | `Program.fs` | | Composition root (§9.3): origin/main plus `initialize` and `createCanonicalIdSource client` | edge | changed |

**Removed:** `Retrievers/Linkfire.fs` (§10).

### 3.2 `KassettenWechsler.DataRetriever.fsproj` edits

- Remove `<Compile Include="Retrievers\Linkfire.fs" />`.
- Add, before `Retrievers\DreiMetaDaten.fs`: `Ids\ProviderUrlIds.fs`, `Retrievers\AudiobookFilter.fs`. Note `Ids\ProviderUrlIds.fs` must be before any `Retrievers\Tkkg\*`. Place it right after `Ids\CanonicalId.fs`. Place `AudiobookFilter.fs` right after `Retrievers\Retrievers.fs`.
- Add, after `Retrievers\DreiMetaDaten.fs` and before `Retrievers\TkkgRetriever.fs`: `Retrievers\Tkkg\SnapshotConfig.fs`, `Retrievers\Tkkg\GitHubContents.fs`, `Retrievers\Tkkg\TkkgSnapshot.fs`. (Moved from `Snapshot/` by plan v1.0 step 2, D5.)
- `Retrievers\TkkgRetriever.fs` stays where it is (after the Snapshot files).
- Remove `PackageReference Microsoft.Playwright` and `PackageReference HtmlAgilityPack` (§10).

Resulting compile order (`[Proposed]`): Constants → Ids/CanonicalId → Ids/ProviderUrlIds → Retrievers/RetrieverIds → Retrievers/Retrievers → Retrievers/AudiobookFilter → Retrievers/DreiMetaDaten → Retrievers/Tkkg/SnapshotConfig → Retrievers/Tkkg/GitHubContents → Retrievers/Tkkg/TkkgSnapshot → Retrievers/Tkkg/TkkgEpisodes → Retrievers/Tkkg/LossGuard → Retrievers/TkkgRetriever → Retrievers/Amazon → Retrievers/Apple → Retrievers/YoutubeMusic → Retrievers/Spotify → Retrievers/SpotifyEx → Retrievers/Deezer → Retrievers/Tidal → Metadata/CanonicalIdSource → Metadata/DmdCanonicalIdSource → Metadata/TkkgWebsiteCanonicalIdSource → Extractors/DdfCoverImages → Merger/MetadataMerger → Merger/Metadata → Cli → Program.

Shared project (`src/shared`): no change.

---

## 4. Snapshot reader

### 4.1 GitHub read (`Retrievers/Tkkg/GitHubContents.fs`, I/O)

`[Proposed]` signature:

```fsharp
val fetchRecordsFile : client: HttpClient -> config: SnapshotConfig.GitHubSource -> Task<Result<string, string>>
// returns the decoded UTF-8 text of the file; Error carries a short message, never a body or token
```

Request (only GET, no body, no retry):

```
GET https://api.github.com/repos/{owner}/{repo}/contents/{path}?ref={ref}
```

- Path segments and `ref` are escaped with `Uri.EscapeDataString` per segment. `path` is split on `/`.
- Headers are set on the `HttpRequestMessage`, **never** on `client.DefaultRequestHeaders`. The shared client in `Program.fs` is used by other retrievers and must not carry the PAT.
  - `Authorization: Bearer <token>`
  - `Accept: application/vnd.github+json`
  - `X-GitHub-Api-Version: 2022-11-28`
  - `User-Agent: KassettenWechsler.DataRetriever`
- Timeout: `CancellationTokenSource(TimeSpan.FromSeconds 30.)` `[Proposed]` (matches lnkto ADR-26).
- No retry (lnkto ADR-22). The existing 5 × 5 s retry in `TkkgRetriever.tryGetString` is not carried over.

Response handling:

| Condition | Result |
|-----------|--------|
| 200, body JSON has `type = "file"`, `encoding = "base64"`, `content` string | decode (below) |
| 200, `encoding` is not `base64` (e.g. `none`, files over 1 MB) | `Error "records file is not base64 (encoding: X); files over 1 MB are not supported by the Contents API"` |
| 200, body is not valid JSON, is not an object, or `type`, `encoding` or `content` is missing or not a string | `Error "GitHub returned an unexpected response for the records file"` |
| 200, `content` is not valid base64 | `Error "records file is not valid base64"` |
| 200, decoded bytes are not valid UTF-8 | `Error "records file is not valid UTF-8"` |
| 404 | `Error "records file '<path>' not found on ref '<ref>' in repo '<repo>' (404): the file does not exist, or the token has no read access to the repository"` (GitHub answers 404, not 403, for a private repo the token cannot see) |
| 401 | `Error "GitHub rejected the token (401): it is expired or revoked"` |
| 403 | `Error "GitHub refused the request (403): token lacks read access to the repository, or rate limit reached"` |
| other status | `Error "GitHub returned HTTP <code>"` |
| `HttpRequestException`, `TaskCanceledException` (timeout) or any other exception not handled above | `Error "GitHub request failed: <exception type name>"` |

Decode: strip all whitespace from `content` (GitHub inserts newlines), `Convert.FromBase64String`, then UTF-8 with `UTF8Encoding(false, true)` (throw-on-invalid). Invalid base64 or invalid UTF-8 is `Error`. The exception is caught inside this module, so none escapes.

Never log or include in an error: the token, the `Authorization` header, the response body.

### 4.2 Record type and strict decode (`Retrievers/Tkkg/TkkgSnapshot.fs`, P)

```fsharp
module KassettenWechsler.DataRetriever.Retrievers.Tkkg.TkkgSnapshot

type TkkgRecord = {
    Number         : int
    Title          : string
    Description    : string
    LinkfireUrl    : string option
    SpotifyUrl     : string option
    AppleMusicUrl  : string option
    AmazonMusicUrl : string option
    DeezerUrl      : string option
    YoutubeMusicUrl : string option
    LastChecked    : DateTimeOffset option
}

/// Validates the lnkto records file text. Collects every problem; never throws.
type Decoded = { Records: TkkgRecord list; EntryCount: int; Dropped: string list }   // v0.3
val decode : json: string -> Result<Decoded, string list>

/// The provider URL stored on the record for the given provider, if any.
val providerUrl : ProviderUrlIds.ProviderKind -> TkkgRecord -> string option
```

`[Proposed]` `decode` follows lnkto's `RecordCodec` approach (`JsonDocument`, per-key `TryGetProperty`), not a DTO deserialiser. A DTO deserialiser cannot tell a missing key from an explicit `null`, and §2.2 needs that distinction.

Validation rules (the lnkto §2.2 rules, restated). v0.3 (D1 = O2): only rule 1 and invalid JSON are file-level errors. Any other violation drops that array entry with **one** warning naming its 1-based position in the array and, when known, its `number`, with all of the entry's reasons joined by `; ` (e.g. `TKKG entry #4 (number 241) dropped: 'title' must not be blank`). `entry #<n>` is always the array position; `record <n>` (§7.2) is always the episode number. Dropped entries count against the record loss guard (§4.3).

1. Top level is a JSON array. `[]` is valid.
2. Each element is an object containing all ten keys: `number`, `title`, `description`, `linkfire_url`, `spotify_url`, `apple_music_url`, `amazon_music_url`, `deezer_url`, `youtube_music_url`, `last_checked`. A missing key is invalid. (The implemented set is `decodeRecord` in `Retrievers/Tkkg/TkkgSnapshot.fs`. lnkto's `youtube_list_id`, §15.2, is not one of them.)
3. Explicit `null` is allowed only for `linkfire_url`, `spotify_url`, `apple_music_url`, `amazon_music_url`, `deezer_url`, `youtube_music_url`, `last_checked`. `null` for `number`, `title` or `description` is invalid.
4. `number` is a JSON integer, `> 0` (lnkto `RecordCodec` invariant), unique within the file. An integer outside the int32 range is reported as out of range, not as "not an integer". Uniqueness is checked on the raw number of every array entry that carries one, including entries that fail another rule, so a duplicate is never hidden by its twin's other errors. v0.3: a duplicate number drops **every** entry with that number.
5. `title` and `description` are strings, non-blank after trim (lnkto `RecordCodec`).
6. `linkfire_url`, if non-null, is a string that parses as an absolute URI with scheme `https`. The five provider URL fields must be `string | null` here; their https rule (TS-06), host and form are checked per link in `TkkgEpisodes.build` (v0.3), where a bad link drops only that link. lnkto's `RecordCodec` currently also accepts `http`; the consumer is stricter on purpose.
7. `last_checked`, if non-null, matches exactly `yyyy-MM-ddTHH:mm:ssZ` (`DateTimeOffset.TryParseExact` with `AssumeUniversal`), per §2.2.
8. `last_checked` must be `null` when `linkfire_url` is `null` (lnkto §3.1 invariant, checked by lnkto's `RecordCodec`). `[Proposed]`
9. Unknown keys are ignored. `[Proposed]`: forward compatibility with lnkto additions.

The consumer does not check provider links here. `TkkgEpisodes.build` checks each one: https (TS-06), the YouTube browse form without query (TS-27), then `ProviderUrlIds.extractId` (§7: host, path, id). A failing link is dropped with one warning `TKKG record <n>: <provider> link dropped, <reason>` (TS-14). Warnings never contain a URL, a query or the token.

### 4.3 Loss guards (`Retrievers/Tkkg/LossGuard.fs`, P) `[Accepted]` (v0.3, D1a, TS-35)

`LossGuard.check limits decoded built` runs after `build`. A limit is `Math.Max(absolute, n * percent / 100)` (integer division). `defaultLimits = { LinksAbsolute = 5; LinksPercent = 5; RecordsAbsolute = 3; RecordsPercent = 5; MinEntries = 100; RequiredProviders = [ AmazonMusic; AppleMusic; YoutubeMusic ] }`. `RequiredProviders` are the providers TKKG serves from the snapshot (`TkkgRetriever.providerKindOf`); a test keeps the two in step. The check fails:
- for a provider with `NonNull >= 1` stored links, when `Usable = 0`, or when `Dropped > Math.Max(5, NonNull * 5 / 100)`;
- for a provider in `RequiredProviders` with `NonNull = 0` (also when it is missing from the counts): a missing or emptied column would otherwise drop that provider's TKKG output silently. Other providers without stored links (Spotify, Deezer) are ignored;
- when `EntryCount < MinEntries` (100): an empty (`[]`) or truncated file;
- when the dropped records exceed `Math.Max(3, EntryCount * 5 / 100)`.

Together these make the guard's promise true: bad data never shrinks the output silently. Every breach is reported, links first (in `ProviderKind` order), then the entry count, then dropped records.

A breach fails the load like any other error (exit 1, before any provider call, no files). The error lists the breaches, then every warning. Transport, auth, config and file-level errors always fail. Every load error starts with `TKKG snapshot: `, because Program prints it under its unrelated "Trying to get cli arguments" step. When the guard passes, `TkkgRetriever.initialize` prints a `TKKG snapshot: <n> warnings` header, then each warning once, before the progress display. `initialize` is memoised per client, so a second call prints nothing; `getSnapshot`, `retriever` and `createCanonicalIdSource` never print.

Live data at v0.3 (142 records): 5 warnings, 0 records dropped; Apple drops 3 links (202, and the shared id of 218/219), Amazon 2 (135, 229), Spotify 1 (151). Stored links: Amazon 86, Apple 141, YouTube Music 23, all above zero; 142 entries, above the minimum of 100. All within the guards. The user reports these to lnkto for correction.

---

## 5. Configuration and startup load

### 5.1 Environment variables `[Accepted]` names, `[Proposed]` path/ref

Read only in `Retrievers/Tkkg/SnapshotConfig.fs` (`environmentLookup`, `Environment.GetEnvironmentVariable`), reached only through `TkkgRetriever.getSnapshot` (v0.3; was `Program.fs`). Parsed by the pure `Retrievers.Tkkg.SnapshotConfig.load`:

```fsharp
val load : lookup: (string -> string option) -> Result<GitHubSource, string list>
type GitHubSource = { Token: SecretToken; Repo: string; Path: string; Ref: string }
```

| Variable | Required | Default | Validation |
|----------|----------|---------|------------|
| `LINKFIRE_DATA_RETRIEVAL` | yes, on every run (v0.3) | none | non-blank. Fine-grained PAT named `LINKFIRE_DATA_RETRIEVAL`, read-only "Contents" on the linkfire-data repo only. The variable has the same name as the PAT and the Albums secret (TS-32). `LINKFIRE_GITHUB_TOKEN` is no longer read |
| `LINKFIRE_GITHUB_REPO` | yes, on every run (v0.3) | none (no hardcoded repo) | `^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$` (`owner/name`), and neither owner nor name is `.` or `..` (a dot-segment is normalised by .NET to another path). Production value `AlbumShuffler/linkfire-data`, supplied by the Albums repo variable (§16) |
| `LINKFIRE_GITHUB_PATH` | no | `data/records.json` (same as lnkto `GITHUB_PATH`) | no leading `/`, no `..` segment, chars `[A-Za-z0-9._/-]` |
| `LINKFIRE_GITHUB_REF` | no | `main` (same as lnkto `GITHUB_REF`) | non-blank, chars `[A-Za-z0-9._/-]`, no `..` |

`SecretToken`: a class wrapping the token. `ToString()` returns `"<redacted>"`. Only `GitHubContents` calls its `.Value`. `[Proposed]`

For `LINKFIRE_GITHUB_PATH` and `LINKFIRE_GITHUB_REF`, unset means the default. Set but blank (after trimming) is an error, `"<variable> is set but blank"`; it never falls back silently to the default.

Collected errors are returned as one `string list`. Messages name variables, never values.

### 5.2 Startup load and failure behaviour `[Accepted]` (v0.3, D6)

`Program.configureRetrievers` calls `do! Retrievers.TkkgRetriever.initialize client` before it returns the retriever map, right after CLI parsing. `initialize` loads the snapshot into the memo and validates it, so a bad config or snapshot fails the run **before any network call to Spotify, Deezer or Tidal**.

There is no content gate (`needsTkkgSnapshot` deleted in v0.3). Every run needs the TKKG settings and makes the GitHub read, even when the input has no TKKG content. The user accepted this cost and may revisit it (plan R1).

Justification for failing early:
- A silent skip would drop TKKG audiobooks from Amazon/Apple/YouTube output, or ship TKKG output without descriptions. Both are silent data loss.
- The existing pipeline already turns any retriever `Error` into a whole-run failure (`operate` uses `List.sequenceTaskResultA`). Failing at startup costs nothing and spares the Spotify rate limit.

Error text: `"TKKG snapshot: TKKG source needs LINKFIRE_DATA_RETRIEVAL and LINKFIRE_GITHUB_REPO; missing: LINKFIRE_DATA_RETRIEVAL"` (`loadWith` adds the `TKKG snapshot: ` prefix to every error).

Exit code: 1, through the existing `TaskResult.defaultWith` in `main`.

---

## 6. Shared filter helper

`[Accepted]` consolidation of the two duplicated `filterItems` helpers into one.

Location: `src/data_retriever/Retrievers/AudiobookFilter.fs`, module `KassettenWechsler.DataRetriever.Retrievers.AudiobookFilter`, pure.

```fsharp
/// Removes items whose Id is in idsToIgnore, or whose Name contains any entry of titlesToIgnore.
val filterItems : idsToIgnore: string list -> titlesToIgnore: string list -> items: Outputs.Audiobook list -> Outputs.Audiobook list

/// filterItems source.IgnoreIds source.ItemNameFilter
val applySourceFilters : source: Inputs.Source -> items: Outputs.Audiobook list -> Outputs.Audiobook list
```

Semantics: copied verbatim from `Spotify.fs:76`. Id match is exact (`List.contains`). Name match is `Name.Contains(toIgnore)`, which is ordinal and case-sensitive.

Call sites:

| File | Line (today) | Change |
|------|--------------|--------|
| `Retrievers/Spotify.fs` | 76 (definition) | delete definition |
| `Retrievers/Spotify.fs` | 186, 210, 236 | `filterItems source.IgnoreIds source.ItemNameFilter` → `AudiobookFilter.applySourceFilters source` |
| `Retrievers/DreiMetaDaten.fs` | 168 (definition) | delete definition |
| `Retrievers/DreiMetaDaten.fs` | 209 | same replacement as above |
| `Retrievers/Amazon.fs` | TKKG branch (new) | `applySourceFilters s` after retrieve (§9) |
| `Retrievers/Apple.fs` | TKKG branch (new) | same |
| `Retrievers/Deezer.fs` | 481–482 | **unchanged**. Inline, case-insensitive name match |
| `Retrievers/Tidal.fs` | 337–338 | **unchanged**. Inline, case-insensitive name match |

Rule: the DDF path already filters inside `DreiMetaDaten`. Do not filter twice; Amazon/Apple filter only the TKKG branch.

`[Proposed]` Deezer and Tidal are not migrated because their name match is case-insensitive and the user limited the consolidation to Spotify, DreiMetaDaten, Amazon and Apple. This leaves two name-filter semantics in the codebase (see §14, OQ-3).

Behaviour change to note: TKKG Amazon/Apple outputs were never filtered. Input `IgnoreIds` and `ItemNameFilter` on TKKG sources now apply. This is intended.

---

## 7. Provider ID extraction

### 7.1 Type and function `[Proposed]`

```fsharp
module KassettenWechsler.DataRetriever.Ids.ProviderUrlIds

type ProviderKind = Spotify | AppleMusic | AmazonMusic | Deezer | YoutubeMusic

/// Some id if the URL is an https URL on an allowed host for the provider, has an album path, and the id has the expected form.
val extractId : ProviderKind -> url: string -> string option

/// Uri.TryCreate absolute and scheme Uri.UriSchemeHttps. Shared by TkkgSnapshot (linkfire_url) and TkkgEpisodes (provider links).
val isHttpsUrl : string -> bool
```

Algorithm (pure, no exceptions):
1. `Uri.TryCreate(url, UriKind.Absolute)`; scheme must be `https`; `Host` must be exactly one of the allowed hosts for the kind (table). Query and fragment are ignored by using `AbsolutePath`.
2. Split `AbsolutePath` on `/`, drop empty segments.
3. The first `album` or `albums` segment is the marker (`ProviderKind.AmazonMusic` accepts both; the others accept `album`). The candidate id is the segment immediately after the marker. Any other segment after the candidate makes the URL `None`, so track, playlist and extra-segment suffixes never yield an id. The candidate must not itself be a marker word. `AppleMusic` is anchored differently (below). `[Accepted]` Amazon takes the segment after `albums` even inside an artist path (OQ-4).
3a. `AppleMusic` `[Proposed]`: the marker must be the segment directly after a two-letter country code (`/{cc}/album/…`), or the first segment of the path. A link whose marker is elsewhere (e.g. `/{cc}/song/album/{n}`) is `None`. After the marker there are either one segment (the id, `/{cc}/album/{id}` or `/album/{id}`) or two (`/{cc}/album/{slug}/{id}`). `[Accepted]` (D2, plan v1.0) `/album/{id}` without a country code is accepted; the slug form without a country code stays `None`, and so does a doubled legacy prefix (`idid…`). The slug must not be all digits, so a numeric segment in the slug position, followed by a second numeric segment, is `None` (a track or a foreign form, TS-25).
4. Apple legacy: if `Host = geo.itunes.apple.com`, the candidate must start with `id`, which is removed. A candidate without the prefix is `None`. `[Proposed]` The prefix is required, not optional: a legacy value without it fails instead of being accepted as is.
5. The candidate must match the charset for its kind. Anything else is `None`.

| Kind | Allowed hosts (exact, https) | Path marker | Id = | Charset | Notes |
|------|------------------------------|-------------|------|---------|-------|
| `Spotify` | `open.spotify.com` | `album` | segment after marker | `^[A-Za-z0-9]+$` | Spotify album id, 22 chars in practice |
| `AppleMusic` | `music.apple.com`, `geo.music.apple.com`, `geo.itunes.apple.com` | `album`, directly after the country code or first in the path (step 3a) | the one segment after the marker, or the one after a non-numeric slug | `^[1-9][0-9]*$` (no leading zero) | Modern links: `/{cc}/album/{slug}/{id}?i={track}` → id is the segment after the slug; `?i=` ignored. Legacy host `geo.itunes.apple.com`: `…/id{digits}` → the `id` prefix is required and removed |
| `AmazonMusic` | `music.amazon.com`, `music.amazon.de` | `albums` (or `album`) | segment after marker | `^[A-Za-z0-9]+$` | ASIN form, e.g. `B0…`. Current code splits on `&` only; the query is now ignored properly |
| `Deezer` | `www.deezer.com` | `album` | segment after marker | `^[1-9][0-9]*$` (no leading zero) | Optional locale segment (`/en/album/{id}`) is accepted by the marker rule |
| `YoutubeMusic` | `music.youtube.com` | `browse`, exactly two segments | the full `MPREb_…` token | `^MPREb_[A-Za-z0-9_-]+$` | Added by §15.3; query ignored, `/playlist` form is `None` |
| Tidal | none | none | none | none | Not in lnkto. No Tidal URL exists in records, so Tidal ids are never derived (§14 OQ-2) |

Notes:
- The "segment after marker, nothing after it" rule (step 3) is what rejects track, playlist and extra-segment URLs for every kind in the table. The host check rejects non-album hosts. The YouTube kind has its own path rule (§15.3).
- Exact host match only. `evil-open.spotify.com`, `open.spotify.com.evil.net` and `http://` are `None`. This mirrors `Core/Providers.fs` in lnkto (ADR-31).

### 7.2 Behaviour on `None` for a present URL (ADR TS-14, amended v0.3)

A record whose provider field is non-null but whose URL yields no id loses that link, with one warning naming the record number, the provider and the reason (`TKKG record 202: Apple Music link dropped, not a valid album link`). The record keeps its other links. It is not silent: the warning is printed, and the loss guard (§4.3) fails the run when a provider loses too many links. Null fields stay the only silent skip (unresolved records, TS-04).

---

## 8. Canonical ID source (`tkkg_website`)

### 8.1 Module `Metadata/TkkgWebsiteCanonicalIdSource.fs` `[Proposed]` following `DmdCanonicalIdSource`

```fsharp
module KassettenWechsler.DataRetriever.Metadata.TkkgWebsiteCanonicalIdSource

[<Literal>] let identifier = "tkkg_website"   // unchanged

/// Pure. Map built once from every usable album of every episode, then fun input -> Map.tryFind.
val toCanonicalId : TkkgEpisodes.TkkgEpisode list -> Metadata.CanonicalIdMatcher

/// Same shape as DmdCanonicalIdSource.createCanonicalIdSource: reads TkkgRetriever's memo for the client (v0.3).
val createCanonicalIdSource : client: HttpClient -> Task<Result<Metadata.CanonicalIdMatcher, string>>
// = TkkgRetriever.getSnapshot client |> TaskResult.map (fun loaded -> toCanonicalId loaded.Episodes)
```

v0.3: `entries` and `buildMatcher` are removed. Link checks and the conflict check moved to `TkkgEpisodes.build` (§3.1, plan step 4).

### 8.2 Mapping rules

- Input: the usable albums of each episode, for all five providers (`Spotify`, `AppleMusic`, `AmazonMusic`, `Deezer`, `YoutubeMusic`, §15.5). `TkkgEpisodes.build` decides which stored URLs are usable (`ProviderUrlIds.extractId kind url` is `Some id`).
- Null URL: contributes nothing. Not an error.
- Key = provider id string (case-sensitive, ordinal). Value = `CanonicalId.create episode.Number`.
- Same key on the same number from two providers: accepted (idempotent), not a conflict.
- Same key on different numbers (conflict): found by `TkkgEpisodes.build` over **all** extractable ids, whatever else is wrong with the records (v0.3; before, the check ran only when every URL extracted, which hid conflicts). The id is dropped from every claiming episode with one warning, and `LossGuard.check` decides whether the run fails. This covers duplicates across providers as well as within one provider.
- Matcher: `fun id -> Map.tryFind id map |> Option.map CanonicalId.create`. Matchers cannot return errors (type `string -> CanonicalId option`), so all validation happens before, in `build` and the loss guard.

Accepted risk `[Proposed]`: the matcher is keyed by id string only, with no provider dimension (the existing `CanonicalIdSource.fs` remarks say the same). Numeric ids (Apple, Deezer) can collide across providers in theory. The conflict check above catches collisions between records, not collisions with unrelated albums from other providers. Accepted for this version.

Accepted risk `[Accepted]` (user decision, QA follow-up; TS-19): because the conflict check in `TkkgEpisodes.build` is also keyed by id string only, a numeric Apple id equal to a numeric Deezer id on a **different** record is treated as a conflict. Current behaviour: the id is dropped from both records' albums with one conflict warning, and the drop counts against each provider's link guard. A false conflict therefore loses two good links loudly, never silently. Revisit by adding the provider to the conflict key (and to the matcher) if it ever happens on live data.

### 8.3 Wiring

`Program.fs` `configureCanonicalIdSources` (v0.3: the `tkkg` parameter is dropped; same shape as origin/main):

```fsharp
Metadata.TkkgWebsiteCanonicalIdSource.identifier, Metadata.TkkgWebsiteCanonicalIdSource.createCanonicalIdSource client
```

The snapshot comes from `TkkgRetriever`'s memo, filled by `initialize`. `createCanonicalIdSource` never loads a second time and never prints.

---

## 9. Retrievers and `Program.fs` wiring

### 9.1 `Retrievers/TkkgRetriever.fs` (v0.3: owns the TKKG source)

```fsharp
module KassettenWechsler.DataRetriever.Retrievers.TkkgRetriever

/// Keep as is.
val createPredefinedTkkgArtist : contentId: string -> Intermediate.Artist

type Loaded = { Episodes: TkkgEpisodes.TkkgEpisode list; Warnings: string list }

/// One episode for one provider. None when the episode has no usable album there (null field, ADR TS-04, or dropped link).
val toAudiobook : ProviderUrlIds.ProviderKind -> TkkgEpisodes.TkkgEpisode -> Outputs.Audiobook option

/// Pure. Maps all episodes for one provider and applies the source filters (D3).
val retrieveFrom : ProviderUrlIds.ProviderKind -> TkkgEpisodes.TkkgEpisode list -> Inputs.Source
                 -> Intermediate.Artist * Outputs.Audiobook list

/// Amazon, Apple and YouTube only (case-insensitive). Other providers reach TKKG through their APIs (TS-22).
val providerKindOf : string -> Result<ProviderUrlIds.ProviderKind, string>

/// settings -> GitHub read -> decode -> build -> LossGuard.check defaultLimits. Never throws, never faults;
/// string-list errors joined with Environment.NewLine, prefixed "TKKG snapshot: ". A guard breach lists the breaches, then every warning.
val loadWith : (string -> string option) -> HttpClient -> Task<Result<Loaded, string>>
/// ConcurrentDictionary<HttpClient, Lazy<Task<'a>>> (ExecutionAndPublication): one call per client.
val memoByClient : (HttpClient -> Task<'a>) -> (HttpClient -> Task<'a>)
val getSnapshot : HttpClient -> Task<Result<Loaded, string>>          // memoByClient (loadWith SnapshotConfig.environmentLookup)
val initialize : HttpClient -> Task<Result<unit, string>>              // by Program.configureRetrievers; memoByClient, prints the warnings once
val retriever : HttpClient -> Inputs.Source -> Task<Result<Intermediate.Artist * Outputs.Audiobook list, string>>
```

Mapping for a usable album of an episode:
- `Id` = `ProviderUrlIds.extractId kind url`, computed once in `TkkgEpisodes.build`
- `Name` = `Title`
- `UrlToOpen` = the stored URL, unchanged
- `Images` = `[]` (unchanged from today)
- `Description` = `Some Description`

`retrieveFrom` cannot fail: unusable links never reach an episode.

Removed from this file: everything listed in §10.

### 9.2 `Retrievers/Amazon.fs`, `Apple.fs` and `YoutubeMusic.fs`

v0.3: the `tkkg` parameter is gone. The TKKG arm is the origin/main arm:

```fsharp
| Constants.TkkgSpotifyId -> TkkgRetriever.retriever client s
```

- DDF arms and the provider-check `failwith` are unchanged. The arms do not filter TKKG books (D3).

### 9.3 `Program.fs`

v0.3: `Program.fs` is origin/main plus the rename and exactly these changes:

```fsharp
let configureRetrievers (client: HttpClient) (spotify: ...) (tidal: ...)
    : Task<Result<Map<string, Retrievers.Retrievers.Retriever>, string>> =
    taskResult {
        do! Retrievers.TkkgRetriever.initialize client
        return (* origin/main retriever array, unchanged *) |> Map.ofArray
    }

// main, where origin/main binds retrievers (right after CLI parsing):
let! retrievers = configureRetrievers httpClient config.SpotifyConfig config.TidalConfig |> TaskResult.mapError List.singleton

// configureCanonicalIdSources:
Metadata.TkkgWebsiteCanonicalIdSource.createCanonicalIdSource client
```

`Program.fs` holds no snapshot, reads no environment variable and has no TKKG-specific code beyond the `initialize` call. Env reads happen only in `SnapshotConfig.environmentLookup`; network I/O for the snapshot only in `Retrievers/Tkkg/GitHubContents.fs`.

Rule `[Accepted]` (D4): the TKKG snapshot is loaded at most once per run, into `TkkgRetriever`'s memo. The retrievers and the canonical source read the memo, so the GitHub read runs once. If a retriever runs without `initialize`, `getSnapshot` loads on first use.

---

## 10. Removals

Each item below was checked with grep across `tools` (`--include=*.fs --include=*.fsproj --include=*.props --include=*.md --include=*.sh --include=*.json`, excluding `bin/` and `obj/`).

| Item | Remove | Grep evidence (unused elsewhere) |
|------|--------|-----------------------------------|
| `Retrievers/Linkfire.fs` (whole file) and its `Compile` entry | yes | `Linkfire` appears only in `KassettenWechsler.DataRetriever.fsproj`, `Retrievers/Linkfire.fs` and `Retrievers/TkkgRetriever.fs:114` |
| `Microsoft.Playwright` `PackageReference` | yes | `Playwright` appears only in the data_retriever fsproj, `Linkfire.fs:5`, `TkkgRetriever.fs` (lines 96–363). No other project or `Directory.Build.props` references it |
| Playwright install and launch code, `Microsoft.Playwright.Program.Main(["install"])` | yes | Only `TkkgRetriever.fs:324–328` (`initializePlaywright`) |
| `HtmlAgilityPack` `PackageReference` | yes `[Proposed]` | `HtmlDocument`, `HtmlNode` and `HtmlAgilityPack` appear only in `TkkgRetriever.fs` and the fsproj. No other file, including `Extractors/DdfCoverImages.fs` |
| `TkkgRetriever.fs`: `startMarker`, `endMarker`, `extractContent`, `tryGetChildNode`, `tryGetThreeDigitNumber`, `buildStringFromOptions`, `tryParseTkkg`, `tryGetLinksFromDetailsNode`, `tryParseNode`, `tryGetString` (5× retry), `step`, `parseTkkgPage`, `TkkgMetadata`, `TkkgIds`, `parseTkkgIdsFromMetadata`, `mapTkkgMetadataToAudiobook`, `initializePlaywright`, `idCollection`, the commented-out block at lines 192–240 | yes | Each is used only inside `TkkgRetriever.fs`. `idCollection` (line 359) has no caller. `parseTkkgIdsFromMetadata` is used only by `mapTkkgMetadataToAudiobook` and `idCollection` |
| `TkkgWebsiteCanonicalIdSource.toCanonicalId` (`failwith "not implemented"`) and its stub `createCanonicalIdSource` | replaced | Only referenced by `Program.fs:157` |
| Local `filterItems` in `Spotify.fs:76` and `DreiMetaDaten.fs:168` | replaced by shared helper | Used only in those two files (§6) |

Not removed (verified used or intentionally kept):
- `Constants.TkkgSpotifyId`, `Constants.TkkgShortname`: used by the retrievers (the gate is gone in v0.3).
- `Tests.fs` in `tests/data_retriever` uses `Program.validateAndInitCanonicalIdSources` and `Metadata` identifiers only. It does not reference `TkkgRetriever`, `Linkfire`, or `filterItems`, so it is unaffected.
- `Deezer.fs` and `Tidal.fs` inline filters: unchanged (§6).
- `tests/linkfire_service/` folder: it is in the tools repo but empty (`ls` shows no contents). Not part of this work. Flag to the user.

---

## 11. Error model

| Layer | Error form | Notes |
|-------|------------|-------|
| `SnapshotConfig.load` (P) | `Result<GitHubSource, string list>` | Missing or malformed variables, all collected |
| `GitHubContents.fetchRecordsFile` (I/O) | `Task<Result<string, string>>` | Every exception caught inside. Messages carry status or exception type only |
| `TkkgSnapshot.decode` (P) | `Result<Decoded, string list>` | `Error` only for invalid JSON or a non-array top level; bad entries go to `Decoded.Dropped` |
| `TkkgEpisodes.build` (P) | `Built` (never fails) | Bad links and conflicts become warnings and counts |
| `LossGuard.check` (P) | `Result<unit, string list>` | One message per breach |
| `TkkgRetriever.retrieveFrom` (P) | plain value | Cannot fail |
| `TkkgRetriever.loadWith` / `getSnapshot` / `initialize` | `Task<Result<_, string>>` | Every exception caught; never a faulted task. Every error starts with `TKKG snapshot: ` |
| `ProviderUrlIds.extractId` (P) | `option` | Failure is `None`; `TkkgEpisodes.build` turns it into a link warning with record context |
| `TkkgWebsiteCanonicalIdSource.toCanonicalId` (P) | plain matcher | Cannot fail |
| `Program.fs` | `TaskResult` with `TaskResult.mapError List.singleton`; `TaskResult.defaultWith` prints and returns 1 | As origin/main; `configureRetrievers` is now a `TaskResult` |

Rules:
- No exception crosses the boundary. The `failwith` calls in the removed TKKG scraper go away with it. The `failwith` in `DmdCanonicalIdSource.toCanonicalId` is out of scope and stays as is.
- Exit codes: 0 success, 1 any error. Nothing is written on error (the write is the last step).
- Logging: the existing `printfn`/`AnsiConsole` output only. Do not print the token, headers, bodies, or the raw JSON.

---

## 12. Testing strategy

### 12.1 Current test setup

`tests/data_retriever/KassettenWechsler.DataRetriever.Tests.fsproj`: net10.0, xUnit 2.9.3, FsUnit.xUnit 7.1.1, `Microsoft.NET.Test.Sdk`, coverlet. Compile list: `Tests.fs` only (one test, canonical-source initialisation). References `src/data_retriever` and `src/shared`.

Needed: add `<Compile Include="…" />` entries for new test files. Use inline JSON strings and inline records, so no `<None CopyToOutputDirectory>` plumbing is required. For the GitHub adapter, use a fake `HttpMessageHandler` subclass that returns a canned `HttpResponseMessage` and records the request.

### 12.2 What to test

| Module | Kind | Cases |
|--------|------|-------|
| `Ids.ProviderUrlIds.extractId` | pure table test | Each kind: valid album URL; `?si=` / `?i=` / `#frag` stripped; `http://` rejected; host lookalikes (`open.spotify.com.evil.net`, `evil-open.spotify.com`) rejected; artist and playlist paths rejected; wrong charset rejected; Apple legacy `geo.itunes.apple.com/…/id123` gives `123`; Apple `id` prefix absent on legacy host gives `None`; Deezer with locale segment; Amazon `albums` path |
| `Retrievers.Tkkg.TkkgSnapshot.decode` | pure | Valid file; `[]` valid; top level not array and invalid JSON are errors; each record-level rule drops the record with one warning (v0.3): missing each key, `null` in `number`/`title`/`description`, `number` 0 or negative or non-integer, duplicates (every entry dropped), blank title, `http://` linkfire URL, non-string provider field, bad `last_checked` format, `last_checked` set with null `linkfire_url`; provider links kept as stored; unknown key ignored |
| `Retrievers.Tkkg.SnapshotConfig.load` | pure | Missing token; missing repo; bad repo format; defaults for path and ref; bad path (leading `/`, `..`); `SecretToken.ToString()` does not contain the token |
| `Retrievers.Tkkg.GitHubContents` | fake handler | Request: method GET, no body, URL shape incl. escaped path and `ref`, `Authorization` on the request, not on the client defaults. Status mapping 200/404/401/403/500. `encoding: "none"` rejected. Base64 with newlines decoded. Invalid base64 and invalid UTF-8 rejected. Timeout (cancelled task) gives `Error` with type name only |
| `Retrievers.AudiobookFilter` | pure | Exact id match; name substring case-sensitive (`"Folge"` does not match `"folge"`); empty lists = identity; `applySourceFilters` equals `filterItems` on the source's lists |
| `Retrievers.Tkkg.TkkgEpisodes.build` (v0.3) | pure | The live defect shapes as a table (drops, warnings, counts); conflict found while other links are bad; same id on one record accepted; warnings contain no URL |
| `Retrievers.Tkkg.LossGuard.check` (v0.3) | pure | Each guard at and one above its limit; `Usable = 0`; `EntryCount` 99 fails and 100 passes, `[]` fails; a required provider with `NonNull` 0 fails and 1 passes, also when missing from the counts; Spotify and Deezer with `NonNull = 0` ignored; `defaultLimits` |
| `Retrievers.TkkgRetriever` | pure + fakes | `retrieveFrom` per kind including filters; `providerKindOf` case-insensitive; `loadWith` with a fake handler and lookup (missing settings make no HTTP call, throwing handler or lookup gives `Error`, errors joined, guard breach lists warnings); `memoByClient` (3 callers released together by a `Barrier`, 1 call; the factory waits, bounded, for all callers, so a racy memo counts 3; another client, a new call). No test calls `getSnapshot`, `initialize`, `retriever` or `createCanonicalIdSource`: they read the process env and the shared memo |
| `Metadata.TkkgWebsiteCanonicalIdSource` | pure | `toCanonicalId` over episodes: every provider id maps to the number; episode without albums contributes nothing; empty list matches nothing; unknown id gives `None`; `identifier = "tkkg_website"` |
| `Program` wiring | existing style | `Tests.fs` as origin/main (`initRequiredCanonicalIdSources`) |

### 12.3 Out of scope

- Live GitHub, live tkkg.de, live Linkfire, Playwright (removed).
- Real PAT handling in CI.
- Manual smoke run: the engineer runs the tools once with a real token before merging. This is an operational step, not a test.

---

## 13. Decisions (ADR log)

| ID | Decision | Status | Note |
|----|----------|--------|------|
| TS-01 | The TKKG retriever stops scraping tkkg.de and Linkfire. It reads lnkto's records file from the private GitHub repo with a read-only PAT. | Accepted | User decision 1 |
| TS-02 | Config comes from env vars: token variable (name per TS-32), `LINKFIRE_GITHUB_REPO`. Positional CLI arguments do not change | Accepted; token name superseded by TS-32 | User decision 2 |
| TS-03 | Optional `LINKFIRE_GITHUB_PATH` (default `data/records.json`) and `LINKFIRE_GITHUB_REF` (default `main`), same defaults as lnkto | Proposed | User asked for proposals |
| TS-04 | Unresolved records (null provider field) are silently skipped. They are absent from that provider's output | Accepted | User decision 4 |
| TS-05 | The snapshot is validated with lnkto §2.2 rules (restated in §4.2) plus RecordCodec invariants. Any violation fails the run | **Superseded (v0.3, D1 = O2):** a violating record is dropped with a warning; the loss guards (TS-35) fail the run when too much is dropped. Reopening intended by the user | User decision 3 |
| TS-06 | Consumer requires `https` for URL fields (stricter than lnkto `RecordCodec`, which allows `http`) | Proposed; rule kept. v0.3: for provider links it is checked in `TkkgEpisodes.build` and drops the link; for `linkfire_url` it drops the record | Follows §2.2 text |
| TS-07 | `IgnoreIds` and `ItemNameFilter` are applied at the Amazon/Apple level after retrieval, not inside `TkkgRetriever` | **Superseded (v0.3, D3):** filters run in `TkkgRetriever.retrieveFrom`, like `DreiMetaDaten`. Reopening intended by the user | User decision 5 |
| TS-08 | One shared `filterItems` helper (`Retrievers/AudiobookFilter.fs`), with the Spotify/DDF semantics verbatim. Used by Spotify, DreiMetaDaten, Amazon, Apple | Accepted | User decision 5 |
| TS-09 | Deezer and Tidal keep inline filters (case-insensitive). Not migrated | Proposed | Their semantics differ, and the user limited the change to four call paths |
| TS-10 | Spotify, Deezer and Tidal API paths are unchanged, except that Spotify calls the shared helper | Accepted | User decision 6 |
| TS-11 | `tkkg_website` is a real matcher built from the records: any provider id in a record's URL maps to `CanonicalId(number)`. Stub removed; follows `DmdCanonicalIdSource` shape | Accepted | User decision 7 |
| TS-12 | Provider ID extraction: host exact-match, https only, album path marker, segment after the marker with nothing after it, query and fragment ignored, charset check (table §7.1) | Proposed | User asked for the rules to be decided and listed |
| TS-13 | Apple legacy `geo.itunes.apple.com/…/id{n}` handling is preserved; the `id` prefix is required and stripped. A legacy id without the prefix is an error (TS-14) | Accepted (preservation) / Proposed (require rule) | User decision 8 requires preservation |
| TS-14 | A non-null provider URL that yields no id is an error, not a skip. Null fields are the only silent skip | **Amended (v0.3, D1):** the link is dropped with a warning (§7.2); loss guards bound the loss | Fail loudly; avoids silently dropping data |
| TS-15 | Startup gate: the snapshot loads when the input has any TKKG content (`ShortName = tkkg` or `ContentId = TkkgSpotifyId`). When the gate is on and config or snapshot is invalid, the whole run fails before any network call. When off, nothing is read | **Amended (v0.3, D6):** kept in spirit. `TkkgRetriever.initialize`, called by `configureRetrievers`, loads and validates before any provider call; a bad config or snapshot fails the run first, exit 1, no files. No content gate (`needsTkkgSnapshot` deleted): every run needs the settings and makes the GET. Accepted by the user, may be revisited | §5.2 |
| TS-16 | The snapshot is loaded once per run in `Program.fs` and shared by Amazon, Apple and the canonical source | **Amended (v0.3, D4):** loaded once into the memo in `TkkgRetriever` (`ConcurrentDictionary` + `Lazy`); `Program.fs` holds no snapshot | One GitHub read per run |
| TS-17 | GitHub access: one GET on the Contents API, PAT in the per-request `Authorization` header only, 30 s timeout, no retry, base64 decode, UTF-8 strict | Proposed | Follows lnkto ADR-22, ADR-26, ADR-30 |
| TS-18 | Files over 1 MB (`encoding: none`) are an error. The Contents API does not return them. Switching to the raw media type is a later change | Proposed | Stated limitation |
| TS-19 | Canonical matcher conflicts (same provider id, different numbers) fail the build at startup. Matcher keyed by id string only; cross-provider numeric collisions accepted as a known risk | Proposed; **moved (v0.3):** the check runs in `TkkgEpisodes.build`, over all extractable ids (unmasked), not in `Program`. **Amended (v0.3, D1):** the id is dropped from every claimant with one warning; loss guards bound the loss. **Accepted risk (user decision, QA follow-up):** the conflict check is keyed by id string across providers, so an Apple id and a Deezer id that happen to be the same number on two different records count as a conflict and are dropped from both records (with the conflict warning). No code change for now | §8.2 |
| TS-20 | Tidal: lnkto has no Tidal field. TKKG-derived Tidal books get no canonical id and no description | Accepted (consequence) | See OQ-2 |
| TS-21 | Removals per §10, including the HtmlAgilityPack package (no other user) | Accepted (Playwright, scraper) / Proposed (HtmlAgilityPack) | User decision 9 |
| TS-22 | TKKG content id constant and Spotify/Deezer/Tidal TKKG paths unchanged | Accepted | User decision 10 |
| TS-23 | Unknown keys in the records file are ignored | Proposed | Forward compatibility |
| TS-24 | Errors are values end to end: `Result` in pure code, exceptions caught inside `GitHubContents`, `TaskResult` in `Program.fs`, exit 1 on any failure | Proposed | §11 |
| TS-25 | Apple album marker anchored after the country code; a numeric slug is rejected, so a second numeric segment after an album id is an error. Numeric ids (Apple, Deezer) have no leading zero (`^[1-9][0-9]*$`); Spotify and Amazon ids are not restricted. **Amended (D2):** `/album/{id}` without a country code is also accepted; `/album/{slug}/{id}` without one and `idid…` stay `None` | Proposed; amendment Accepted | §7.1 steps 3a, charset column; found in QA; D2 in `tkkg_restructure_plan.md` |
| TS-26 | Set-but-blank `LINKFIRE_GITHUB_PATH` or `LINKFIRE_GITHUB_REF` is a configuration error; unset uses the default (§5.1). An integer outside int32 is reported as out of range (§4.2 rule 4). The duplicate-number check uses the raw number of every entry, so a duplicate is reported even when its twin has another error (§4.2 rule 4) | Accepted (QA findings); duplicate effect **amended (v0.3, D1):** detection kept, every entry with the number is dropped with a warning | Fail loudly on silent fallback and hidden duplicates |
| TS-35 | TKKG loss guards (§4.3): per provider with stored links, `Usable = 0` or more than `max(5, 5 %)` dropped links fails; more than `max(3, 5 %)` dropped records fails. **Added (QA follow-up):** fewer than `MinEntries` (100) entries fails; a provider TKKG serves from the snapshot (Amazon, Apple, YouTube Music) with no stored links fails. Constants in `LossGuard.defaultLimits` | Accepted (v0.3; additions are user decisions) | D1a; tuned on the live data, cheap to change. The additions close the empty-file and missing-column gaps found in QA |

---

## 14. Open questions

Each question lists what it blocks and my recommendation. Engineer may start all work except the item noted.

| ID | Question | Blocks | Recommendation |
|----|----------|--------|----------------|
| OQ-1 | lnkto's spec §2 example shows a Spotify URL on `/artist/…`. Are TKKG records' Spotify, Apple, Amazon and Deezer URLs album-level links? | `ProviderUrlIds` Spotify rule (§7.1) and TS-14 behaviour. Engineer can implement the rules as written; the first real run tests this | Confirm album-level links with the user before the first real run. If an artist link appears, TS-14 fails the run loudly and the data should be corrected in lnkto. Do not relax the rule to accept artist links. **Superseded (v0.3, D1):** an artist or other non-album link is dropped with a warning; the rule is not relaxed. Reopening intended by the user |
| OQ-2 | Tidal coverage. lnkto has no Tidal field, so TKKG-derived Tidal books get no description. Accept, or add `tidal_url` to lnkto? | Nothing in this design. Affects expectations for Tidal output only | Accept for this version. Adding a Tidal field is a lnkto spec change (§2 and §2.1), owned by the user |
| OQ-3 | Name filter case sensitivity. TKKG Amazon/Apple now inherit the case-sensitive Spotify/DDF semantics, while Deezer and Tidal are case-insensitive. Acceptable? | Nothing; it changes only matching for `ItemNameFilter` entries whose casing differs | Accept. If the user wants uniform behaviour, that is a separate change touching Deezer and Tidal, which are out of scope here |
| OQ-4 | Amazon `…/artists/{x}/albums/{id}` gives `{id}`. The rule takes the segment after the `albums` marker even inside an artist path. | Nothing. Accepted by the user's decision | Keep as is. The id is still the album id; the artist path does not change what is extracted. Revisit only if Amazon records contain such links and the user objects |
| OQ-5 | Decoder strictness. Today one invalid record fails the whole run (TS-05). The linkfire-data consumer spec suggests skipping invalid records instead. Keep fail-the-run, or skip and report? Owner: user | A future change to TS-05 and §4.2. Nothing in v0.2: the live file (142 records) decodes with zero violations | No change in v0.2. Decide before lnkto adds fields or relaxes its own validation. **Resolved (v0.3, D1 = O2):** skip and report, bounded by loss guards (§4.3) |

No other open items. Everything else in this document is decided or proposed.

---

## 15. YouTube Music addendum

**Status:** `[Proposed]` unless marked. Added for the YouTube Music provider. Sections 1–14 are unchanged except where this section says it extends them.
**Depends on:** lnkto `src/youtube_music_design.md` (ADR-42 to ADR-56), which owns the stored form and the rules for converting links.

### 15.1 Scope and ownership

- lnkto owns the stored form: `youtube_music_url` is always `https://music.youtube.com/browse/MPREb_…`, never the playlist form (lnkto ADR-43, ADR-51).
- The tools never fetch YouTube and never derive a browse ID from a page. They read the stored browse URL and map it. `[Accepted]` (TS-31)
- The tools repo's YouTube TKKG arm follows the Amazon and Apple arms exactly (§9.2, §6). `[Accepted]` (TS-29, user decision 3)

### 15.2 Snapshot reader (`Retrievers/Tkkg/TkkgSnapshot.fs`)

- `TkkgRecord` gains `YoutubeMusicUrl: string option`, placed after `DeezerUrl`.
- `decode` requires the key `youtube_music_url` (ten keys, §4.2 rule 2). `null` is allowed. A non-null value must be a string; `https` (TS-06) is checked per link in `TkkgEpisodes.build` (v0.3).
- lnkto also writes `youtube_list_id` (ADR-55). The consumer does not read it, does not require it, and ignores it as an unknown key, so it needs no change for that key.
- Consumer check, stricter than lnkto's codec: a non-null value must match `^https://music\.youtube\.com/browse/MPREb_[A-Za-z0-9_-]+$` with no query or fragment. v0.3: checked in `TkkgEpisodes.build`; any other value drops that link with one warning (`TKKG record <n>: YouTube Music link dropped, not a music.youtube.com browse URL`). `[Proposed]` (TS-27)
- `providerUrl` gains the `ProviderKind.YoutubeMusic` case. Link warnings from `TkkgEpisodes.build` use display name `YouTube Music` (v0.3; `unusableUrlError` removed).

### 15.3 Provider ID rule (`Ids/ProviderUrlIds.fs`, §7.1)

- `ProviderKind` gains `YoutubeMusic`. Allowed host: `music.youtube.com` (exact https).
- Id: the id is the full token `MPREb_…`, including the `MPREb_` prefix. The prefix keeps it apart from numeric and alphanumeric ids of the other providers, so the canonical matcher cannot mix them up. `[Proposed]` (TS-28)
- Path rule, explicit and not left to the generic marker rule: `AbsolutePath` split on `/` must be exactly `["browse"; id]`, and `id` must match `^MPREb_[A-Za-z0-9_-]+$`. Query and fragment are ignored. Every other shape gives `None`, including `/playlist?list=OLAK5uy_…` (lnkto never stores that form, so it must not produce an id).
- Table row for §7.1:

| Kind | Allowed hosts | Path marker | Id | Charset | Notes |
|------|---------------|-------------|----|---------|-------|
| `YoutubeMusic` | `music.youtube.com` | `browse`, exactly two segments | the full `MPREb_…` token | `^MPREb_[A-Za-z0-9_-]+$` | Query ignored. `/playlist` form gives `None` |

### 15.4 YouTube TKKG arm

- `Retrievers/YoutubeMusic.fs` gains a TKKG arm and a provider check, like `Amazon.fs` (v0.3: no `tkkg` parameter):

```fsharp
let retriever (client: HttpClient) (s: Inputs.Source) : ... =
    // provider check as in Amazon.fs, against Constants.YoutubeProviderName
    match s.ContentId with
    | Constants.DdfSpotifyId
    | Constants.DdfkSpotifyId -> DreiMetaDaten.retriever client s
    | Constants.TkkgSpotifyId -> TkkgRetriever.retriever client s
    | _ -> failwith "... does not support any other content than DDF, DDFK & TKKG ..."
```

- `Program.fs` passes nothing TKKG-specific to the YouTube retriever. The DDF path is unchanged.
- `UrlToOpen` is the stored browse URL, unchanged (§9.1). This is what makes the local YouTube Music app open the album.
- The shared `AudiobookFilter.applySourceFilters` runs once, inside `TkkgRetriever.retrieveFrom` (v0.3, D3; TS-07 and TS-29 superseded). DDF is still filtered only inside `DreiMetaDaten`.

### 15.5 Canonical matcher

- `TkkgEpisodes.build` includes the YouTube field through `providerUrl ProviderKind.YoutubeMusic`; `toCanonicalId` maps the full `MPREb_…` string to `CanonicalId.create episode.Number`. Conflict rule TS-19 applies unchanged.
- Collision check: the `MPREb_` prefix and underscore cannot occur in the Spotify, Amazon, Apple or Deezer id shapes of §7.1, so no cross-provider collision is possible for YouTube keys. The existing accepted risk (§8.2, cross-provider numeric collisions) does not apply to YouTube.

### 15.6 Tests (additions to §12.2)

| Module | Cases |
|--------|-------|
| `Ids.ProviderUrlIds.extractId` (`YoutubeMusic`) | `/browse/MPREb_…` valid; `?si=` and `#frag` stripped; `/playlist?list=OLAK5uy_…` gives `None`; `http://` gives `None`; `music.youtube.com.evil.net` and `www.youtube.com/browse/MPREb_…` give `None`; `/browse/` with no id, or with an extra segment, gives `None`; id with a bad character gives `None` |
| `Retrievers.Tkkg.TkkgSnapshot.decode` | Ten keys required; missing `youtube_music_url` drops the record; `null` accepted; other strings kept for the build (v0.3) |
| `Retrievers.Tkkg.TkkgEpisodes.build` (v0.3) | `http://`, playlist-form and `?si=` values drop the YouTube link with a warning |
| `Retrievers.TkkgRetriever` (YouTube kind) | Null field skipped; present field mapped with `Id = MPREb_…`, `UrlToOpen` = stored URL, `Description` set |
| `Retrievers.YoutubeMusic` TKKG arm | `IgnoreIds` and `ItemNameFilter` applied to TKKG books (tests in `TkkgRetrieverTests.fs`); DDF arm unchanged |
| `Metadata.TkkgWebsiteCanonicalIdSource` | `MPREb_…` maps to the record number; same id on two numbers gives `Error`; unknown id gives `None` |

No live YouTube request in tests.

### 15.7 ADR log additions (continue §13 numbering)

| ID | Decision | Status | Note |
|----|----------|--------|------|
| TS-27 | Consumer requires the browse form for `youtube_music_url`; a playlist or other value is an error that fails the run (TS-14 rule) | Proposed; rule kept. **Amended (v0.3):** checked in `TkkgEpisodes.build`; a non-browse value drops that link with a warning | §15.2; lnkto ADR-51 |
| TS-28 | YouTube provider id is the full `MPREb_…` token, prefix included; query ignored; `/playlist` form is `None` | Proposed | §15.3 |
| TS-29 | YouTube TKKG arm mirrors Amazon and Apple: retrieve, then shared filter in the arm | Accepted; filter location **superseded (v0.3, D3):** the arm is `TkkgRetriever.retriever client s` and the filter runs in `TkkgRetriever`. Reopening intended | User decision 3 |
| TS-30 | Canonical matcher includes YouTube ids, with TS-19 conflict rule (v0.3: the amended rule, id dropped from all claimants); no provider dimension | Accepted | User decision 3 |
| TS-31 | Tools never fetch YouTube and never derive browse IDs; lnkto owns the conversion | Accepted | lnkto D2 |

### 15.8 Open items

No new open items for the tools. The lnkto open questions OQ-Y1 to OQ-Y5 (`src/youtube_music_design.md` §10) apply. OQ-Y1 (query dropped) affects only the stored form, so the consumer rule in §15.2 already accepts it.

---

## 16. Deployment: Albums workflow

**Status:** `[Accepted]` env wiring (user decisions); `[Proposed]` executable name (TS-33).

The Albums repo (`album-data`, `.github/workflows/update.yml`) downloads `data-retriever-linux-x64.tar.gz` from a Tools release (`download_scripts_net`, tag = manual input > `vars.TOOLS_VERSION` > latest tag) and runs the binary on a self-hosted runner.

### 16.1 Environment of the "Retrieve current data from providers" step

| Variable | Source | Note |
|----------|--------|------|
| `LINKFIRE_DATA_RETRIEVAL` | `${{ secrets.LINKFIRE_DATA_RETRIEVAL }}` | Only this step gets it. Never echoed |
| `LINKFIRE_GITHUB_REPO` | `${{ vars.LINKFIRE_GITHUB_REPO }}` | Not hardcoded in the workflow. Value `AlbumShuffler/linkfire-data` |
| `LINKFIRE_GITHUB_PATH`, `LINKFIRE_GITHUB_REF` | not set | Defaults `data/records.json`, `main` (§5.1). Setting them to an empty string is an error (TS-26), so do not add them as `${{ vars.X }}` placeholders |

### 16.2 Executable name (TS-33)

Decision: the workflow calls **`./KassettenWechsler.DataRetriever` only**. No fallback to `./AlbumShuffler.DataRetriever`, and no `<AssemblyName>` override to keep the old name.

Rationale: every release that still has the old name scrapes Linkfire and fails on the current input with HTTP 403, and it does not read `LINKFIRE_DATA_RETRIEVAL`. A fallback would only let the workflow start a binary that is known to fail. Pinning such a release is not a working rollback, so supporting both names buys nothing.

Cost: the workflow cannot run a release older than the first `KassettenWechsler` release. If it does (pinned `TOOLS_VERSION`, or the change is merged before that release exists), the step fails at once with "No such file or directory" (exit 127). That is a loud failure and is acceptable.

Order (one-way for the Albums run): tag and release Tools first, then merge the Albums change. A push to Albums `main` triggers the workflow.

Would change if: a release with the old name has to stay runnable, e.g. TKKG is removed from the input and an old release becomes a real rollback target. Then add a two-line fallback (run whichever of the two binaries exists).

### 16.3 ADR log additions

| ID | Decision | Status | Note |
|----|----------|--------|------|
| TS-32 | The token env var is `LINKFIRE_DATA_RETRIEVAL`, the same name as the PAT and the Albums secret. `LINKFIRE_GITHUB_TOKEN` is not read, with no alias. Supersedes the token name in TS-02 | Accepted | User decision 1 (v0.2) |
| TS-33 | Albums calls `./KassettenWechsler.DataRetriever` only; Tools releases before the rename are not supported by the workflow | Proposed | §16.2 |
| TS-34 | Albums passes `LINKFIRE_GITHUB_REPO` from `vars.LINKFIRE_GITHUB_REPO` and the token from `secrets.LINKFIRE_DATA_RETRIEVAL` to the retrieve step only; path and ref are left unset | Accepted | User decisions 2, 3 (v0.2) |
