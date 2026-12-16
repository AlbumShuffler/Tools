# Design note: global duplicate-title filter for retriever results

| | |
|---|---|
| Version | 1.0 |
| Status | Accepted (decisions fixed by the user; R2 and R4 resolved 2026-12-15, see section 8) |
| Branch | `fix/duplicate-album-titles` |
| Depends on | `Retrievers/Retrievers.fs` (`Retriever` type), `Program.fs` `configureRetrievers` |
| Supersedes | nothing |

## 1. Problem and rule

Spotify now lists some episodes of "Professor van Dusen" and "Oscar Wilde & Mycroft Holmes" several times. The copies have the same title and different album IDs, for example an "Audiobook" copy and one or two "Album" copies. A dry run gave 207 IDs for 109 titles (pvd) and 134 IDs for 73 titles (owmh).

**Rule (decided):** within the result of **one retriever call** (one source: one provider and one artist), two audiobooks are duplicates when their `Name` values are **byte-identical**. The comparison is ordinal and case-sensitive, with no trimming or normalisation. From each group of duplicates, keep the audiobook with the **ordinal-smallest `Id`**. Drop the others and log them. There is no dedupe across providers or across artists.

## 2. Module and public API

A new file `Retrievers/DuplicateTitles.fs` defines the module `KassettenWechsler.DataRetriever.Retrievers.DuplicateTitles`. In the fsproj, add it directly after `Retrievers\AudiobookFilter.fs`, which puts it at line 15. That is after `Retrievers.fs` (it needs the `Retriever` type) and before `Program.fs`.

The logic does not belong in `AudiobookFilter`. That module applies the user's per-source configuration, while this module applies a global data-quality rule. They change for different reasons.

```fsharp
/// One group of same-titled audiobooks that was collapsed into one.
type DroppedDuplicates = { Title: string; KeptId: string; DroppedIds: string list }

/// Kept audiobooks, one entry per collapsed title, and every audiobook dropped for having no title.
type TitleFilterResult = { Kept: Outputs.Audiobook list; Duplicates: DroppedDuplicates list; Untitled: Outputs.Audiobook list }

/// Pure. Drops untitled audiobooks (section 2.1), then dedupes the rest (order rule in section 4).
val removeDuplicateTitles : items: Outputs.Audiobook list -> TitleFilterResult

/// Pure. Builds the warning text for one collapsed title (format in section 5). Has no markup.
val describe : source: Inputs.Source -> artist: Intermediate.Artist -> dropped: DroppedDuplicates -> string

/// Pure. Builds the warning text for one untitled audiobook (format in section 5). Has no markup.
val describeUntitled : source: Inputs.Source -> artist: Intermediate.Artist -> album: Outputs.Audiobook -> string

/// Effectful decorator. Runs the inner retriever. On Ok, removes untitled and duplicate-titled audiobooks and
/// prints one warning per untitled audiobook and per collapsed title. On Error, returns the result unchanged.
val withoutDuplicateTitles : retriever: Retriever -> Retriever
```

How to build the pure core from built-ins, without hand-written helpers:

- Use `List.groupBy (fun a -> a.Name)`. F# string equality is ordinal and case-sensitive, so this is exactly the rule.
- In each group, pick the kept item with `List.sortWith (fun a b -> String.CompareOrdinal(a.Id, b.Id)) |> List.head`. Use `String.CompareOrdinal` explicitly and do not depend on the default `compare`. `sortWith` is stable, so if the same ID appears twice, the first one wins.
- A group of size 1 produces no `DroppedDuplicates` entry.

### 2.1 Untitled albums

**Decision (user, 2026-12-15):** an audiobook whose `Name` is null, empty or whitespace-only (`String.IsNullOrWhiteSpace`) has no title. It is **excluded with a warning**. Untitled audiobooks are removed with `List.partition` before grouping, so they are never grouped with each other or with anything else, and each one is reported individually in `TitleFilterResult.Untitled` (input order). The order rule in section 4 applies unchanged to the titled audiobooks.

## 3. Wiring (one line in Program.fs)

Change the `return` in `configureRetrievers` to this:

```fsharp
return retrieverArray |> Map.ofArray |> Map.map (fun _ r -> Retrievers.DuplicateTitles.withoutDuplicateTitles r)
```

- This is the single point that every retriever result flows through (`operateForSingleContent` looks up `retrievers[source.ProviderId]`). All providers are covered with one line, and Program still knows nothing about providers or content.
- Each call to the decorated retriever dedupes only its own result. The decorator keeps no state between calls, so it cannot merge across artists or providers.
- An `Error` passes through untouched. Exceptions propagate exactly as they do today.
- The decorator runs before `operateForSingleContent`'s `TaskResult.map`, so the item count shown in the progress display is already the deduped count.

## 4. Ordering rule

**The kept item takes the position of the first occurrence of its title. All other items keep their relative order.**

- This is what `List.groupBy` does already: groups come out in order of each key's first appearance. Concatenating the kept items in that order is all that's needed, with no index bookkeeping.
- An episode stays where the provider first lists it, no matter which copy wins on ID. When a new copy shows up later in the API list, the episode does not move.
- If there are no duplicates, the output is identical to the input, including its order.

## 5. Logging

- **Where:** in `withoutDuplicateTitles`, after the inner retriever returns `Ok`. This runs inside the Spectre Progress context.
- **How:** `AnsiConsole.MarkupLineInterpolated($"[yellow]WARNING[/] {message}")`, the same call as `TkkgRetriever.fs:110`. Do **not** use `printfn`. Spectre's live progress renderer redraws around writes that go through `AnsiConsole`, so those lines appear above the progress area. `printfn` bypasses Spectre and can garble the display. The interpolation hole also escapes `[`/`]` in titles, which matters because titles are untrusted provider data.
- **Format:** one line per collapsed title. Build it with `describe` and use `source.ProviderId`, `artist.Name` and `source.ContentId`:

  `WARNING Duplicate title on spotify for 'Professor van Dusen' (content <ContentId>): "Title" kept <keptId>, dropped <id1>, <id2>`

  Untitled audiobooks get one line each, built with `describeUntitled`, printed before the duplicate lines:

  `WARNING Album without title on spotify for 'Professor van Dusen' (content <ContentId>): dropped <albumId>`

- **Concurrency:** sources run as concurrent tasks, so warnings from different sources can interleave line by line. Each line is a single write and is self-describing, so this is acceptable.
- **Volume:** today this prints about 160 lines per run (98 for pvd and 61 for owmh, from the dry run). The user chose this. See section 8.

## 6. Interaction with existing filters and retrievers

| Concern | Behaviour |
|---|---|
| `AudiobookFilter.applySourceFilters` (`IgnoreIds`, `ItemNameFilter`) | Runs **first**, inside the inner retriever. Dedupe only sees what is left. Side benefit: the user can choose which copy wins by putting the smaller ID in `IgnoreIds`. |
| Deezer, Tidal, YoutubeMusic (no source filters today) | Get the dedupe anyway, because it wraps every map entry. |
| DDF (`DreiMetaDaten`) and TKKG (`TkkgRetriever`), also when reached through Amazon, Apple or YoutubeMusic | The rule applies to them too. It is harmless as long as their titles are unique per source, which is expected because the titles include episode numbers. The TKKG `LossGuard` runs inside the inner retriever before dedupe and is not affected. Verify this in the dry run (see section 8). |
| `MetadataMerger`, Elm generator | No change. They receive fewer items, and canonical-id matching works per item. |

## 7. Tests (new `tests/data_retriever/DuplicateTitlesTests.fs`, xUnit + FsUnit)

`removeDuplicateTitles`:
1. Empty list gives an empty list and no drops.
2. No duplicates gives the input unchanged, including order, and no drops.
3. One pair, with the larger ID first in the input: the smaller ID is kept, at the first occurrence's position. One drop entry with the correct `KeptId` and `DroppedIds`.
4. A triple: the smallest ID is kept and two IDs are dropped in one entry.
5. Two independent duplicate titles, interleaved with unique titles: each title is resolved on its own, and the order of the survivors follows section 4.
6. Ordinal ID comparison: IDs that differ only in case or that sort differently under culture rules (for example `"a1"` and `"B1"`) resolve by `String.CompareOrdinal`.
7. Titles that differ only in case are **not** merged.
8. Titles that differ only in whitespace (trailing space, double space, NBSP) are **not** merged.
9. The same ID with the same title twice collapses to one item. The drop entry lists that ID.

`describe`: contains the provider, the artist name, the title, the kept ID and every dropped ID.

`withoutDuplicateTitles` (use a stub `Retriever` built with `Task.FromResult`):
10. An inner `Error "x"` is returned unchanged.
11. On `Ok`, the artist is unchanged and the list is deduped.
12. Applied per call: two calls with different sources whose lists share a title. Each result still contains that title, so nothing leaks between calls.

Untitled albums (section 2.1) and log output:
13. Null, empty and whitespace-only names are all dropped and reported in input order; titled items keep their order.
14. Untitled items are not grouped with each other.
15. A list with only untitled items gives an empty kept list.
16. `describeUntitled` contains the provider, artist name, ContentId and album ID.
17. Log output: with `AnsiConsole.Console` redirected to a `StringWriter` (restored in `finally`, test in a non-parallel xUnit collection), one duplicate title containing `[X]` and one untitled album print exactly one line each, with `[X]` rendered literally.

## 8. Risks and open points

| # | Item | Status / owner |
|---|---|---|
| R1 | Legitimately different releases with the same title under one artist (for example parts that share a name) **will be merged**. This is accepted per the user's decision. There is no mitigation now. Every merge shows up in the log, and `IgnoreIds` can steer which copy is kept, but nothing can keep both. | Accepted |
| R2 | The kept ID can differ from the ID that is currently published, if a newly appeared copy has a smaller ID. If Spotify later adds a copy with an even smaller ID, the kept ID changes again. Downstream code is unaffected, but the frontend stores blacklisted album IDs in the browser's `localStorage`. 81 of the 154 currently published duplicated episodes will switch once to a smaller twin ID, which breaks those blacklist entries (the episode reappears until the user blacklists it again). The user explicitly accepted this risk on 2026-12-15 in favour of the stateless smallest-ID rule; previously published IDs are **not** tracked. | Accepted (user, 2026-12-15) |
| R3 | About 160 warning lines per run make the console noisy. If the noise hides real warnings, keep the per-title lines but add a one-line count per source, or move the lines to a verbose flag. That would be a new decision. | Accepted for now |
| R4 | DDF/TKKG titles are assumed to be unique per source. | Resolved (user, 2026-12-15). The 2026-12-14 dry run showed same-title pairs for DDF on Amazon, Apple and YouTube: dreimetadaten.de lists "und die schwarze Katze" (Serie 4) and "und die singende Schlange" (Serie 25) a second time as Spezial re-recordings. The filter keeps the smaller ID (the Serie originals) and drops the Spezial versions. The user accepted this loss: no album- or provider-specific code. Tidal DDF/TKKG/DDA same-title pairs in the same run were genuine twins. |
