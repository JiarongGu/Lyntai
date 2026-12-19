# Changelog

All packages version in lockstep from `src/Directory.Build.props` (`VersionPrefix`).
From 1.0, **SemVer 2.0** applies: breaking public-API changes require a major bump (gated by
`ApiSurfaceTests`; see `docs/DECISIONS.md` — the 1.0 API freeze). Pre-1.0 (≤ 0.31.x) minor bumps could carry breaking
changes — each is called out below.

**Amended 2026-07-29 (`docs/DECISIONS.md` — the deferred-SemVer-strictness rule):** while every consumer is one of the owner's own
applications, a **documented** break may ship in a MINOR release. Every break is still gated by
`ApiSurfaceTests` and still called out under a **Breaking** heading here — only the version-number
consequence is relaxed. Strict SemVer resumes as soon as any third party depends on Lyntai.

**What `### Breaking` MEANS here (`docs/DECISIONS.md` D161):** an entry is Breaking iff it names an ACTION
some consumer or implementer must take — edit a call site / `using` / `PackageReference`, add a
ctor-or-deconstruction slot, implement or accept a changed seam default, or recompile a precompiled caller —
and every Breaking entry ends by naming that action. A pure addition goes under **Added** even though it
moves the `ApiSurfaceTests` baseline: the baseline gates DELIBERATENESS (D8), not breakage, and it moves for
every addition.

## Unreleased

### Breaking

- **The Dreaming sample uses one ranked index** (**D398**). A page's `Original` now contains the
  ranked search, including any refinements. **Use `graph.Index` for the selected graph and
  `snapshot.BuildAsync(DreamReading.Originals)` for the original-only reading in place of `graph.Originals`.**

- **A recall with a `Limit` of zero or less returns no items on every engine** (**D404**). Through 3.5.3 the graph, lexical and
  semantic engines returned nothing for it while the curated engine's query-less recall and a blend, and a blend's view, read it as
  unbounded, so the same query answered differently by engine. A curated engine, a blend over any members and its view now return
  an empty page too. **A caller that passed 0 or a negative `Limit` to mean "everything" passes null for the engine's default, or a
  positive bound.**
- **The composer surfaces a caller's mistake instead of composing without memory** (**D391**). Through 3.5.3
  `MemoryComposition.ComposeAsync`, and so `EngineBackedPromptComposer`, swallowed every failure of the recall and returned the
  base prompt; an unknown lens or ranking name and an incoherent valid-time reading now throw, as they do through a blend and a
  walk. **A host composing with a name its engine may not hold catches `KeyNotFoundException`.**
- **The edges a write makes are a set of linking policies, and a repeated write no longer thickens them** (**D393**).
  `IMemoryLinkingPolicy` (`Lyntai.Memory.Linking`) decides which edges a write makes; `SimilarityLinkingPolicy` and
  `SubjectLinkingPolicy` ship and are registered by default, `AddMemorySimilarityLinking`, `AddMemorySubjectLinking` and
  `AddMemoryLinking<T>` configure or add one, and `UseGraph(linking:)` chooses per engine. Through 3.5.3 re-remembering an entry
  added weight to its similarity and subject edges, lengthening its half-life; it now restamps them. **`AnnotationLinkK` is
  `SubjectLinkingOptions.Links`; `GraphMemoryOptions.MinSimilarity` no longer sets where a write links (that is
  `SimilarityLinkingOptions.MinSimilarity`) nor what `SalienceContext.SimilarCount` counts (that is `SimilarCountFloor`), and
  keeps only the update-candidate floor. A host that set `MinSimilarity` above 1 to stop linking leaves the similarity policy out
  instead. An app link or a declared link may not take a kind a registered linking policy owns.**
- **An expansion is one request record** (**D390**). `IExpandableMemory.ExpandAsync(MemoryExpansion)` is the member an engine
  implements; the positional overloads build one, and a blend, a view, the memory tools and a walk forward the whole record, so a
  field added to it (`TaskKey`, `Lens`, `Chosen`) reaches the owner; `IMemoryView.ExpandAsync` takes the lens too. **A host's own
  expandable engine must implement the record form and honour `TaskKey`; a host's own view takes the `lens` parameter.**
- **A graph store's neighbour read returns one row per reached entry and edge kind, and says where each came from**
  (**D384**). `IMemoryGraphStore.NeighboursAsync` takes a `GraphNeighbourRequest` (the frontier, a cut per kind, optional kinds
  to read or exclude, an optional total cap) in place of `(ids, limit)`, and `GraphNeighbour` gains `From` and `Kind` (`""` for an
  untyped link). An entry reached by two kinds is two rows. **A host's own `IMemoryGraphStore` must implement the request form
  and return the kind and the source of the strongest edge of each kind; a caller of the old overload passes
  `new GraphNeighbourRequest(ids, limit)`.**
- **An edge says whether it counts as a connection and whether writing it again adds weight; batched linking is
  required** (**D385**). `GraphEdgeWrite` gains `Connects` (default true; null keeps what the stored edge says) and `Accumulate`
  (default true) and `GraphLink` gains
  `Connects`; `Degree`, `Strength` and the strength ages read only connecting edges, and `M202611281825_MemoryEdgeConnects`
  adds the `connects` column on both SQL backends (every existing edge connects). `IMemoryGraphStore.LinkManyAsync` no longer
  has a default body. **A host's own `IMemoryGraphStore` must implement `LinkManyAsync`, storing both flags; a host that
  migrates its own schema adds `connects INTEGER NOT NULL DEFAULT 1` to its edge table.**
- **A graph store removes edges by kind and finds the entry written before another** (**D386**). `IMemoryGraphStore` gains
  `RemoveEdgesAsync` and `PrecedingAsync` (with `GraphPrecedingRequest`: a scope and a metadata key and value), both required.
  `M202611281851_MemoryNodeMeta` adds `lyntai_memory_node_meta`, one row per metadata pair, kept by triggers on the node table
  and backfilled. **A host's own `IMemoryGraphStore` must implement both members; a host that migrates its own schema adds the
  table, its index and the triggers.**
- **The edge kinds the engine writes are renamed and reserved, and the recalled-together edge has a kind** (**D387**).
  `MemoryEdgeKinds` names them: `resembles` (was `similar`), `shares-subject` (was `subject`), `recalled-with` (the edges a recall
  writes between what it returned, untyped until now), with `disputes` and `amends`. `GraphMemoryEngine.LinkAsync` refuses a
  reserved kind with `ArgumentException`, and the option `CoActivationCap` is renamed `GraphMemoryOptions.CoRecallCap`. **A host that
  linked with one of those kinds names its own; a host that set `CoActivationCap` sets `CoRecallCap`; a store's existing edges
  keep their old kind until its data is re-entered.**
- **Model2Vec leaves the unknown token out of the mean, as the reference `model2vec` does** (**D367**). Through 3.5.3 `Model2VecProvider`
  averaged the `[UNK]` row in for every word its vocabulary could not piece, so such a text embedded differently from the reference, and a
  text of only such words was that row rather than the zero vector. `Model2VecProviderOptions.IncludeUnknownToken` keeps the old mean, and
  `WordPieceTokenizer.UnknownId` names the id. **A host with vectors this provider stored must re-embed them, set
  `IncludeUnknownToken = true`, or declare a new `UseVectorSpace` id.**
- **Model2Vec cuts a long text as the reference `model2vec` does** (**D374**). Through 3.5.3 `Model2VecProvider` pooled every token of
  a text, where the reference pools at most its model's `max_length` (512 when `config.json` names none, as potion-base-8M's does not):
  the first `max_length` × median-token-length characters, then the first `max_length` tokens, the unknown one dropped after that.
  `Model2VecProviderOptions.EmbedWholeText` keeps the whole text. **A host with vectors this provider stored for texts past the cut must
  re-embed them, set `EmbedWholeText = true`, or declare a new `UseVectorSpace` id.**
- **A LlamaSharp `ContextSize` past the model's trained context is refused** (**D368**). Through 3.5.3 it reached the native context: a
  modest overage ran with llama.cpp's overflow warning, and a size the machine could not hold killed the host process with no verdict. The
  provider now compares it with the trained context the loaded weights state and answers `Failed` before any native context exists. A
  value within the trained context that exhausts memory still aborts the host. **A host that set `LlamaSharpOptions.ContextSize` above its
  model's trained context must lower it or leave it unset.**
- **A retrying or polling job keeps its place in its partition** (**D357**). Through 3.5.3 a partition's head that retried or polled
  moved its `available_at`, and the next job ran first despite `JobSpec`'s strict FIFO. `lyntai_job` gains a nullable `queued_at`
  (`M202611151000_JobQueuedAt`, backfilled), which `JobStoreSql.Insert`, `Replay` and `ClaimCandidateWhere` read; a replayed job rejoins
  at the back, and a head that keeps polling holds its partition with no bound. **A host store running `JobStoreSql` over its own table
  must add a nullable timestamp column `queued_at` backfilled from `available_at`, and a host's own `IJobStore` must keep a retrying or
  polling head ahead of its partition.**
- **A trace step's `Sequence` outside `int`'s range is refused** (**D358**). Through 3.5.3 SQLite and the in-memory store kept one and
  Postgres threw; `ITraceStore.SaveAsync` now throws `ArgumentException` on every backend and writes nothing. **A host that stamps its own
  `Sequence` must keep it within `int`'s range.**
- **The memory tools' `<engine>_expand` expands only inside the task the host pinned** (**D241**). Through 3.5.3 it read the
  node a reference named in whichever task held it, so an agent could expand, and reinforce, an entry of another task. It now
  hands the engine the task in `MemoryExpansion.TaskKey` (**D390**), and a reference of another task reads as a missing one.
  **A host whose own `IMemoryEngine` expands must honour `TaskKey`, or its expand tool reads across tasks.**
- **A mistake the caller made now fails where it was made, in six places that used to hide it** (**D255**). Through 3.5.3 a blend or
  `MemoryWalk` logged and swallowed a member's `KeyNotFoundException` or `ArgumentException`, so an unknown `RankingPolicyName` or an
  incoherent validity read as an empty recall; `GraphMemoryEngine.PruneAsync` with a floor above 1 removed everything or nothing by
  age policy and one with a negative `olderThan` removed everything; `RememberAsync` stored a blank claim; a portable import took a
  negative age or link weight; `AddVectorToolSelector` with no embedding backend failed quietly on every run; `CoActivationCap` took any
  count. **A host that named a ranking policy only some of a blend's graph members hold must register it on each; one that passed a
  floor outside 0 to 1, a negative span, a blank claim or a negative age must pass a legal value; one that registered the vector
  tool selector must give `AddLyntai` a vector backend or drop the call; and a cap above 100 must come down.**

- **Three inputs that used to run wrongly are refused** (**D266**, **D267**, **D269**). A `.cmd` or `.bat` launcher (the npm install of `codex` on Windows) was handed
  arguments `cmd.exe` re-parses, so a `&`, `|`, `<`, `>`, `^`, `%` or a line break could run a second command; `ProcessRunner` now throws `ArgumentException` before the spawn.
  The Codex door refuses a stdio MCP server's variable named `LYNTAI_MCP_TOKEN_*`, `CODEX_HOME` or an account key, and two servers giving one variable two values.
  `OnnxProvider.FromDirectory` throws `InvalidDataException` for an export declaring last-token, max or weighted-mean pooling or a `Dense` module, which it mean-pooled silently.
  **Pass `OnnxProviderOptions.Pooling` to run such an export with the pooling you choose, and a `.cmd` launcher no argument holding those characters.**
- **A cron that never occurs is refused where it is registered** (**D318**). Through 3.5.3 `AddCronSchedule` and the schedule store took `0 0 30 2 *` and the scheduler warned at the first tick;
  `JobScheduleRules.Validate` now throws `FormatException` for it, so `AddCronSchedule`, `AddJobSchedule` and `KeyValueJobScheduleStore.SetAsync` refuse it and a stored one is skipped as invalid.
  **A host that registered such an expression must correct or drop it.**

- **An empty vector and a non-http(s) base URL are refused** (**D326**, **D329**). Through 3.5.3 the in-memory and SQLite vector stores took an empty vector (Postgres refused one), so a row no query could score was stored; `UpsertAsync` now throws `ArgumentException` on every backend, and `IVectorStore` says an implementation must. `AddHttpProvider` and `AddOllamaProvider` accepted a `BaseUrl` such as `localhost:11434` (a URI whose scheme is `localhost`) and threw out of the HTTP client on the first call; they now throw `ArgumentException` at registration for a non-blank one that is not an absolute http or https URL. **A host that stored an empty embedding must skip it, and one that gave a scheme-less `BaseUrl` must write the scheme.**

- **A graph engine's `LinkAsync` refuses an entry linked to itself.** Through 3.5.3 the call returned and wrote nothing, since every
  shipped store drops an edge from an entry to itself; it now throws `ArgumentException`, so a caller learns its link was not made.
  **A host that links an entry to itself must drop the call.**

- **A policy declaring provenance bit 63 is refused when the engine is composed.** Through 3.5.3 `MemoryProvenance.ValidateProvenanceBits`
  accepted it while `Pack` masked it away, so the policy always read as `None`; it now throws `ArgumentException`. **A BYO policy on
  bit 63 must move to a bit from 32 to 62.**

### Changed

- **A walk's default selector no longer teaches the engine** (**D392**). Through 3.5.3 every expansion a `WalkAsync` made reset
  and grew what it opened, though the default selector opens the engine's own first arrivals. Those expansions now read; a walk
  given a `SeedSelector`, an explicit expansion and the expand tool learn as before. **A host relying on a plain walk to keep
  entries alive passes a selector or expands them itself.**
- **A long CJK query reaches the text index to its end** (**D383**). Through 3.5.3 `SearchTerms` kept at most 32 grams of a spaceless
  run, and a Chinese or Japanese sentence is one run, so a query past about 34 characters matched by its opening words alone.
  `SearchTerms.MaxTermsPerToken` is now the query's own cap of 256; a query whose runs stayed under the old cap yields the same terms.
- **`generate_fetch` delivers under a job id derived from the backend and the operation** (**D371**), where it used a fresh `Guid`,
  so a sink keyed on the job id replaces a redelivery instead of accumulating it.
- **A NUL in stored text is U+FFFD on every backend, and Postgres now stores a lone surrogate** (**D359**). Through 3.5.3 SQLite kept
  U+0000, the in-process stores returned it, and Postgres refused it, as its driver also refused a lone surrogate the other backends
  stored as U+FFFD. The key-value, conversation, prompt, curated and memory stores now replace both at the write and the lookup on every
  backend; a NUL in a search query still splits it. A SQLite or file-system row that already holds a raw NUL in its key is no longer
  found by that key.
- **A secret is bound to its name** (**D355**). `KeyValueSecretVault` and `EnvelopeSecretVault` now seal each secret's name with its
  value, so a blob copied over another name in the store throws `CryptographicException` there instead of decrypting past an access
  policy that gates by name; a secret written before still reads. **A build that predates this cannot read a secret it writes: once a
  store has been written, do not roll back or run an older build over it.** To bind existing secrets, call `RebindAsync()` once while
  nothing else writes the vault, then set `RefuseUnboundSecrets` (or register with `refuseUnboundSecrets: true`). The plaintext vault is
  unchanged.
- **A reply's `Usage` is what the backend billed for the call, whatever the verdict** (**D350**). Through 3.5.3 a failed CLI turn's
  usage was dropped, an empty `Final` the router fell over from lost its usage while the next candidate was billed, and a response-cache
  hit replayed the first call's usage into a tool loop, the orchestrator and a trace step. A failed reply and an `Error` chunk now carry
  the usage the provider read (`CliOutputEvent.Failure(string, TextUsage?)` is the new overload), the router adds every candidate it
  moved on from to what it returns, a cache hit carries none, and `BudgetedTextClient` records a failed stream's spend. After a fall-over a
  router reply's `Usage.InputTokens` is the attempts' sum; each attempt's own figure stays on its `chat` span. The HTTP provider's own
  failures carry it too: a streamed content filter or refusal, a tool-call finish that assembled no call, a zero-content or broken stream,
  and an empty, malformed or in-band-error reply, whose one resend returns both attempts' usage added together.
- **A Claude `result` whose `subtype` begins with `error` is a failed turn whatever `is_error` says** (**D353**), on the one-shot
  provider and the agent door alike. Any other subtype stays an answer, and `is_error: true` beside `success` stays a failure. claude
  2.1.325 was recorded pairing `error_max_turns` with `is_error: true`, so this guards a CLI that drops the flag.
- **SQLite, Postgres and the HTTP, generation and agent layers: sixteen edges ruled** (**D324**–**D339**). SQLite's substring fallback (a query under three characters) folds case beyond ASCII, so `Да` finds `да`; a NUL in a query splits it as whitespace does. A Postgres conversation append takes a per-thread advisory lock, so eight concurrent appenders to one thread all succeed. An OpenAI `refusal` ends `Refused` on both wires with one request, a stream that errors after content and never reaches its terminator ends `Error`, a NaN or infinite `Temperature` answers `Unsupported` before sending, a server that ignores `stream:true` is read as its buffered answer, and a base ending in any version segment (`/v4`, `/v1beta`) gets no `/v1`. A `Timeout` or `RateLimited` fetch retries a generation job (bounded by its attempts) where it failed for good; `generate_backends` lists only providers that produce an image, video, audio or 3d asset; ComfyUI's `temp` previews are dropped when the run saved an output. A streamed Claude answer and Codex's `FinalText` separate assistant messages with a blank line; a CLI prompt starting with `-` under argument delivery answers `Unsupported`, and the flattened prompt keeps tool calls and results with their ids; a hand-over resumes only over its own newest turn and the recorder keeps only the host's request from a prompt a hand-over built. `TextRequest.MaxTokens` and `Temperature` say to leave both unset for an OpenAI reasoning model.
- **Five places where the file, in-memory and SQL stores disagreed now agree** (**D261**–**D265**). The file backend keeps a `next-id` file beside
  its curated and memory records, so a removed id is never handed out again after a restart (through 3.5.3 removing the highest freed it, and a stale
  `UpdateAsync(id, expectedRevision)` could land on another entry). The in-memory and file stores replace a lone surrogate with U+FFFD in the key-value,
  conversation, prompt, curated and memory domains, as SQLite stores it, where the file backend threw and the in-memory one kept it. `ListKeysAsync` and
  `ChatThreads.Page` order by UTF-8 bytes in process, so a character past U+FFFF sorts after U+E000 to U+FFFF as in SQLite. Every vector store's
  `UpsertAsync` throws `ArgumentException` for a NaN or infinite component and stores nothing; `IVectorStore` now says an implementation must.
  A response cache with `CacheOptions.MaxEntries` of 0 or less stores nothing on every backend, where the SQL caches kept one entry.
- **Eight places in scoring, memory and tokenizing now refuse or isolate what they used to take wrongly** (**D281**, **D283**, **D285**, **D287**, **D288**, **D291**, **D292**).
  `ScoringService` skips, with a warning, a score below 0 or above 1; `JudgeAgreement.Compare` throws `ArgumentException` for a NaN or infinite score, and two empty series keep an
  exact agreement of 1.0 with a `Count` of 0. `EnrichingConversationStore` runs every `IConversationEnricher` and then rethrows the fault (an `AggregateException` when several threw),
  where a throwing first enricher skipped the rest. A graph export throws `InvalidDataException` before its first line for a non-finite number, an import accepts an empty scope or headline,
  `ScoringVerificationPolicy` with an `EndorseCount` of 0 or less reports no opinion without calling the backend and warns once, and `SemanticSeedSource` returns the live seeds a limit
  allows past a stale top match. A `tokenizer_config.json` whose root is not an object keeps the defaults, and a corrupt `tokenizer.json` (an invalid regex, a null piece or replacement) throws `InvalidDataException`.
- **Storage: eight places where the stores raced, disagreed or took a wrong input now do not** (**D293**–**D300**). Both migration runners take a per-database lock
  (a Postgres advisory lock, a SQLite named mutex), as does `PostgresVectorStore`'s `CREATE EXTENSION`, so two processes starting against an empty database take turns
  where the second used to fail. The in-memory and file `IMemoryStore`s recall in two passes as the SQL stores do, so a query with a longer term and a short spaceless one finds
  the same entries everywhere. A write never evicts the row it just stored (new `MemoryEviction.Survivors`, `ApplyAsync` and `CapEvictSql` overloads). A new SQLite migration indexes
  `lyntai_memory_subject(node_id)`, where a node delete scanned the table; Postgres has none yet. **`UseSqliteStorage`, `SqliteConnectionFactory` and the SQLite migration runner throw
  `ArgumentException` for `:memory:`** (each connection saw its own empty database), `IResponseCache.SetAsync` and a graph write refuse a null key or engine with
  `ArgumentNullException`, the file backend's prompt-save window is documented, and `SqliteConnectionFactory.DbPath` no longer offers copying the `.db` alone as a backup.
- **Recall, stored stability, burst state, an abandoned stream and two options maps** (**D306**–**D311**). A spaced word loses the punctuation at its ends before it becomes a search term,
  so `Who is the spouse?` finds `the spouse is Alice` on every backend (a symbol stays: `C++`, `$100`). `GraphMemoryEngine` stores no stability below the prune's floor, so a BYO age policy
  returning `Encoding = 0` is unretrievable to the curve and to the prune alike. `BurstDampenedAgePolicy` forgets an engine a window old, with no change to any tick, and its doc says a burst is
  not bounded in length. A traced text stream abandoned after its caller cancelled records its step on a token of its own, bounded at five seconds. `RateLimitOptions.PerConsumer` and
  `BudgetOptions.PerConsumer` say they are set before the first call. A malformed metadata cell keeps failing the read, now stated on `CuratedMetadataJson.Deserialize` and pinned on SQLite and Postgres.
- **Kept runs, schedules, MCP results and judge verdicts: eleven edges now behave as their documents say** (**D312**–**D314**, **D316**, **D317**, **D319**–**D323**). A word sent after `StopAsync` is refused `Busy`
  and writes no prompt; a dispose that had to kill the agent ends `Disposed` with the kill in `Diagnostic`, where it said `run-killed`; the woken-turn quiet timer reads the turn's state inside its gate.
  `AgentAccountPool.ReportReadingAsync` lifts a hold whose recovery is a stated reset and never a service's `RetryNotBefore`. An interval schedule counts from its due slot, so a late tick no
  longer pushes every slot after it; a handler's cancel answered by another exception ends `Cancelled`, not a retry or a dead letter; removing a stored schedule leaves the next run of a build-time
  schedule of the same name. `McpToolset` describes each image, audio and blob block in a result, in order and beside the text, with its media type and size. The hosted MCP accept loop survives an
  `HttpListenerException` while the listener is up. `LlmScorerBase` leaves a dimension unscored for a `score` outside 0 to 1 or not finite, where it clamped `7` to a perfect score, and
  `JsonExtract.TryParseObject` and `TryReadObject` try a later `{` (at most eight) when a balanced one in prose is not JSON. A job with no handler on the claiming worker stays `Failed` (**D315**), now said with the replay a mixed fleet needs.
- **Five behaviours are now stated and pinned** (**D282**, **D284**, **D286**, **D289**, **D290**): a throwing `IScorer.Applies` surfaces, a failing prompt override renders the default and not the next layer,
  `TraceOrdinals.Stored` decides per step, `MemoryContentKey` hashes UTF-8 with a lone surrogate as U+FFFD, and a blend's explicit `Limit` wins over the authoritative tier.
- **A stdio MCP server's variables no longer travel in Codex's argv, the agent doors wait 15 minutes of silence, and a rate limit on stderr holds the account** (**D267**, **D268**).
  `env` is passed to codex by name (`env_vars`) with the values in its environment, and the bearer variable is now `LYNTAI_MCP_TOKEN_<NAME>`. `LyntaiOptions.AgentTimeout`
  (15 minutes) is the inactivity window of the Codex, Claude and ACP doors when a turn names none; text calls keep two. A stderr `429` is a `Limit` failure, not `Fatal`.
- **A run ends when a grandchild holds the pipes after the child exited, and a throwing stdin producer ends the exchange with its own fault** (**D266**). The runner waits
  2 s of silence, kills the tree and returns what it read; a producer's exception closes stdin, kills the child and is rethrown. The kill
  ends that grandchild on Windows; off Windows it was reparented to init when the child exited, and nothing reaches it (**D376**).
- **Local inference: a RoBERTa-family export reads 512 where it declared 514, a forward pass is at most 128 rows, and a Model2Vec vocabulary longer than its table no longer dilutes the mean** (**D269**, **D270**).
- **The media router advances past a submit that never reached its backend, and its stream door is traced, struck and billed like the others** (**D271**–**D275**).
  A `SubmitAsync` throw that provably never left the process (a refused connection, a failed name lookup) used to escape the router and skip the remaining candidates; it now strikes the host,
  advances, and is rethrown only when no candidate accepted, so a durable job still retries. `MediaRouter.StreamAsync` opens a `stream` span per attempt, and a failure after data strikes the
  host as one before it does. `BudgetedMediaRouter` settles a stream's cost on the terminal chunk only, not on every progress chunk that carries one. `MediaInput.From(role, Uri, …)` stores the
  URI's wire form (`a%20b.png` stays escaped) where it stored the unescaped one; a relative URI keeps the string it was written as.
- **Provider pool and admission edges** (**D276**–**D280**). `BoundedProviderPool` reads a monotonic clock by default, so a system clock step no longer keeps entries past `IdleTimeout` or retires them all;
  an `IdleTimeout` of 0 or less is documented as no reuse, and the pool's docs say it keeps no single instance per key past that timeout (bound use with admission). `ConfigureProviderAdmission` composes onto a
  `ProviderAdmissionOptions` the host registered by type or factory before `AddLyntai`, where each call used to add an instance the container never read. An `InactivityPause` subscriber that throws no longer
  fails the `Hold` or leaves it paused for good. `QueuedOperation.FromThrownSubmit` documents that a caller rethrows its own cancellation first.

- **A pool's never-idle timeout, an empty media stream, a cancel after a render and four smaller edges no longer misbehave.**
  `ProviderPoolOptions.IdleTimeout` of `TimeSpan.MaxValue` or `Timeout.InfiniteTimeSpan` now means never; the first threw on every access and the second retired every entry on every access.
  A media stream whose only chunk is a terminal one falls over to the next candidate instead of completing empty, and a null or `Ok`-with-no-artifacts response from a backend of your own is a failure
  to fall over. A caller's cancel arriving after a render returned no longer drops what it spent from the usage ledger. A stated recovery date at the calendar's edge reads as an unknown recovery
  rather than throwing out of the classifier. `EmbeddingRouting.EmbedAsync` throws when a backend returns a different number of vectors than texts, an empty `TextAttachment.Uri` is read as none,
  and a pool disposes an instance it refused for its id.
- **A memory walk rethrows a caller's mistake at every step, a blend's view recall fails open per view, and a graph import refuses an optional field of the wrong type.**
  A walk whose expansion threw an `ArgumentException` or `KeyNotFoundException` ended quietly; it now propagates as it does on step 1. One throwing member view no longer loses the
  whole blend's view recall. A link `kind`, an `endedReason` or a `recheck` that is not a string is refused rather than read as absent, and a blend's import refusal names the line
  the file's own editor shows. A trace step's `OffsetMs` is never negative after a wall-clock step back, and a rejected version-store prompt is named as a version rather than a key.
- **A composed retention factor is held to what the policies declared, a throwing salience composition no longer fails a write, and a traced stream records under the scope ambient when it was called.**
  `ModulatedRetrievability` now clamps the factor a BYO `IMemoryRetentionCompositionPolicy` returns to `[1, the product of the declared maxima]` (non-finite as 1), as it already did each policy's.
  A salience composition that throws stores the write with no signals instead of throwing from `RememberAsync`. A stream made inside `TextCallTracing.Into` records on that recorder wherever it is read,
  and one made outside a scope never lands on a recorder the reader happens to have open.
- **Curated memory: kinds order by UTF-8 byte on the in-memory and file stores, a Postgres curated update no longer writes back a stale field, and a Postgres recall of two-character words finds every row holding one.**
  `ICuratedMemoryStore` documents a byte-ordinal kind order, which SQLite and Postgres kept and the in-memory and file stores broke for a kind past U+FFFF. An unchecked Postgres
  `UpdateAsync` now locks the row it reads, so a concurrent edit of another field is not overwritten. A Postgres `RecallAsync`, `SearchAsync` or graph `SeedAsync` whose query has no index-friendly
  term (`配偶 客户`) matched only rows holding the whole phrase; it now matches rows holding any word, as the other backends do. SQLite's curated composition accepts more than
  32,766 scopes.
- **The file backend deletes only its own `.md.tmp` leftovers**, never a `.tmp` file a person put in a record directory; and `LazyMigratingConnectionFactory.OpenAsync` returns a
  faulted task when the first migration fails, and migrates nothing for a cancelled token.
- **A keyed link writes no edge between entries of two engines** (**D260**). `LinkKeyedAsync` documents that an endpoint the engine does not hold writes nothing and leaves
  no receipt, but SQLite and Postgres wrote the edge and an `Applied` receipt, and the in-memory and file stores wrote the edge while reporting `false`. Every store now skips it.
  The un-keyed `LinkAsync` is unchanged.
- **A CLI's own error line is no longer streamed as the answer, a failure with no message is still a failure, and an MCP server's URL must be http or https** (**D257**).
  A Claude assistant line carrying `error` (the login prompt) was delivered as content before the `is_error` result ended the stream, so the router could not fall back; it now
  waits for the result. A backend `Failure` event with an empty message returned the partial text `Ok` buffered and `Error` streamed; both paths now fail it. A non-zero exit
  with an empty stderr quotes the stdout tail. An `Http` agent MCP server whose URL parses as a file URI (a path) ends the turn `mcp-server-invalid` instead of registering nothing.
- **A negative token count on a backend's wire reads as 0 and a negative cost as absent** (**D258**), so a usage tracker's recorded spend never goes down.
- **A prune that empties a scope releases its vector collection, so a changed vector space can index the scope again** (**D259**). A graph engine's prune removed each
  pruned entry's vector but left the collection and its space stamp, so after the declared space changed, the next write into the emptied scope was refused by the stamp and
  stored with no vector. The collection is now dropped whole when no entry of the scope survives the prune.

- **A recall reinforces only what it returned, a zero character budget keeps the first item, and a history recall links no ended entry** (**D255**).
  An entry the budget cut was reinforced and logged as if returned; a budget of zero meant unbounded on a recall and the entry alone on
  an expansion; a history recall paired ended entries into co-activation edges. A spaced search term is now measured in code points,
  as the trigram index counts it, an all-non-finite signal bag keeps the stored one on the in-memory store as it does on SQL, and a
  tool-loop turn that throws closes its span with an error status.

- **A call a caller cancelled does not fall over, and a response cache that fails does not fail the call.** A provider torn down by the caller's cancel can
  throw something other than the cancel; the text router now rethrows the cancel instead of striking the host and calling the next candidate. A cache whose store throws on
  a read is a miss and on a write returns the reply it was handed, where the exception used to replace a reply already billed. An empty model keys like an absent one, a TTL or a
  reservation lifetime of `TimeSpan.MaxValue` means never rather than an overflow, a rate-limit permit is not taken for a caller already cancelled, and a cooldown that lapsed
  unseen no longer swallows the next failure of its host.
- **The embed, rerank and media routers no longer fall over for a caller who cancelled, an out-of-range duration in the environment is ignored, and a ledger is not a budget.** A torn-down transport's throw is the caller leaving on every router now (a render or a submit is not repeated on the next candidate). A `LYNTAI_*_SECONDS` too large for a `TimeSpan`, or `Infinity`, is ignored like a malformed one, where it threw out of `AddLyntai`. Embeds and reranks are governed by the tracker `AddUsageBudget` registers, not by any `IUsageTracker` that a storage package's usage tracking also registers.
- **An MCP tool's text resource and resource links reach the model, and a malformed argument string no longer calls the tool.** `McpToolset` read only text blocks of a result, so a file-read tool's embedded resource became `[resource content]`; it now reads it and names a link beside the text (a blob or an image is still described). An argument string that is not a JSON object answers an `error:` observation instead of calling the tool with its defaults.
- **Concurrent trace and score saves of one session succeed on Postgres, a trace read is one snapshot, and a very long recall query runs on SQLite.** Through 3.5.3 four savers of one trace failed `23505`, two score batches in opposite order could deadlock, a trace read racing a re-save could return the old header with the new steps, and the Postgres score aggregate named a scorer by the database collation where the other stores take the byte-greatest. On SQLite a size-budget eviction or an access touch over about 32,000 entries failed, and a query of about a thousand words fell open to nothing; a query now yields at most 256 terms, the leading ones, on every backend.
- **A hosted MCP tool that failed or was refused answers `isError`, and a bearer token is not printed.** Through 3.5.3 the endpoint a CLI's agent calls answered a failed,
  blocked or denied call as a plain successful string. `McpEndpoint.ToString()` and `AgentMcpServer.ToString()` no longer list the token. Disposing the host twice is safe.
- **A judge's unknown winner is no verdict, a constant series has no correlation, and a recovery envelope has an iteration ceiling.** `LlmPairwiseComparer` read any
  winner but `a` and `b` as a tie; `JudgeAgreement` reported a correlation for a constant series that is not exactly representable; and a stored envelope naming billions of
  KDF iterations now fails as a corrupt one, at 10 million, where it ran for hours.
- **An HTTP registration with no `BaseUrl` is unavailable instead of a throw, and an Azure host named `openai-…` keeps its `/openai/v1` surface.** A vector or rerank
  registration whose `BaseUrl` is empty (as `AddAzureOpenAiProvider` seeds it) threw `UriFormatException` while the container resolved providers; it builds and answers `NotConfigured`.
  A base URL whose host merely starts with `openai` was taken for an `/openai` path and composed `/v1/…`; a whitespace key sends no `Authorization` header; a cancel while a streamed
  error body is read propagates; and an Ollama tool call replayed with non-object arguments is sent as `{}`.
- **An ONNX export with no token axis is refused when it is loaded, and a truncated model2vec file says so.** A pooling head over a graph whose output has no per-token axis threw
  `IndexOutOfRangeException` on every call; `OnnxProvider.FromDirectory` now throws `InvalidOperationException` naming the output, and disposes the session it opened. A cut-short `model.safetensors` is an
  `InvalidDataException`, not an `EndOfStreamException`.
- **Generation backends no longer throw for a very long budget, hand sd-cli a relative path, or call an empty piper run a success.** A request `TimeoutSeconds` past about 49.7 days (or a `TimeSpan.MaxValue`
  option) threw out of every HTTP backend's fail-safe call and now means no deadline. sd-cli's binary, model, work and LoRA paths are made absolute; a size side near `int.MaxValue` keeps its ceiling; a piper run that
  streams no audio is `Failed`; an init image whose media type does not parse is `Unsupported`; and a ComfyUI or fal operation id that is not one path segment sends nothing.
- **A running job stays cancellable, and a finished one is recorded through a shutdown.** One failed store read no longer ends the cancel poll, a store timeout
  no longer ends the poll or the slot heartbeat, and a handler's outcome is written even when the pass is already stopping. A cron that never occurs is said once
  per schedule, a cron of Feb 29 is found across 2100, and the in-memory job store keeps its own copy of a stage's arguments.
- **A vector listing by a prefix with an emoji in it finds its collections on SQLite and Postgres.** The in-memory usage total is exact after every consumer is reset, and
  its score aggregate names a scorer as the SQL stores do. On the file backend a thread whose first write was cut short can be created again, a prompt save that failed leaves no revision
  behind, and a hand-made copy of a curated or memory file is one entry that a removal takes with it.
- **A login Codex could not refresh is a sign-in the account needs,** a `declined` command item is an error result, and a command lookup on Windows answers from PATH, never from the working directory.
- **A rate-limit stamp the Claude door cannot read as a date is no time, where it ended the turn with no terminal.** A `resetsAt` written in
  epoch milliseconds threw out of the reader (the protocol door's rejection shares the read); a cost too large for a double reads as no
  cost; an `init` that repeats the id of an earlier `system` frame is the announced start. The HTTP agent door's terminal states its `Turn`,
  and `RetryingAgentSession` shows the caller one terminal even from an inner session that yields two, and reads an empty `ResumeToken` as no
  conversation to resume.
- **A keyed end or confirmation that lost a race on Postgres answers the winner's receipt,** where it answered `Changed` with no receipt;
  a refused supersession on the relational stores reports a predecessor it did not move at the revision it still has; and the memory
  tools' refusal for another task's entry reads as a missing one, without naming the other task.
- **A keyed retry answers its receipt before it reads the entries, and a stale supersession costs nothing.** A keyed relation, end,
  confirmation or supersession checked its entries (not valid now, removed since) before the store looked up the key, so the retry a
  receipt exists for threw once the world had moved; the lookup now comes first. A relation's receipt answers only while its target is
  held. A supersession whose predecessor is no longer at the revision read returns before the embed and the age policy's advance, which
  it moved for a write that never happened. A `ReceiptRetention` too long for the clock never expires rather than throwing from every keyed call.
- **A supersession names at least one predecessor, each once; the successor among them reads `Refused`.** The relational, in-process and file
  stores stored a successor that ended nothing for an empty list, failed a repeated id as `Changed`, and read the successor as its own
  predecessor `Changed` where the in-process store read it `Refused`. The engine never sent either; a caller of
  `ISupersedingMemoryGraphStore.SupersedeWithAsync` directly gets an `ArgumentException` for the first two.
- **The file store appends a keyed refresh's receipt after the memory file, and a lost receipt append leaves the process level with the
  disk.** A receipt written ahead of a refresh's file would answer a repeat for a change the file never took; a keyed end or
  confirmation whose receipt append failed left the process behind the disk until a restart.
- **A view's check also guards `RevisionOfAsync`, a blend's due sweep skips a graph member that cannot confirm, and the write tools bound
  more.** A refused reference reads as a missing one for its revision as for its expansion. `DueAsync` on a blend threw for a graph member
  over a store that holds no confirmation, where it is documented to add none. The remember and end tools refuse a `headline`, `reason` or
  `evidence` past `MaxContentChars` and a `supersedes`, `disputes` or `amends` list past `MaxRefs`.
- **A prune leaves an entry that states an end, and a read of ended history reinforces nothing.** `PruneAsync` removed a
  superseded, `ValidTo`-bounded or ended associative entry past the floor or `olderThan` as it removed any other, taking its
  history with it, and a `History` recall or an expansion by reference reset its age. On every store an entry with a successor, a
  `ValidTo` or an end with a reason is now spared by a prune and left untouched by a reinforcement; only `ForgetAsync` removes it.
- **A kept ACP run places what it cannot read on the turn that runs, releases a request held for an approver when the run ends,
  and reads a deep line.** An unknown request or notification mid-turn is unread on that turn, one between turns waits for the next;
  a dispose, a kill or a crash cancels each approver's token; a line nested past 64 levels is answered; a task event seen before a
  prompt no longer makes a failed turn read `Taken`; an unread kind is cut to 128 characters; and the auth code is spelled the same
  in every culture. `AgentRunOptions.WokenTurnQuiet` is refused above 49 days, which a timer cannot count.
- **The agent account pool reads a hold a newer build wrote as still holding,** where an unknown `cause`, `subject` or `recovery`
  word dropped the hold and freed its seat. It also stores a restriction's `Window` and `Scope`, skips a blank or repeated id
  instead of failing every load, and refuses an `AttemptLease` or `UnknownProbeAfter` above 3650 days, which threw from every pick.
- **`AgentTranscriptRecorder` leaves a subagent's words and tools out** and keeps the words so far when a start only carries an id.
- **The agent account pool repeats a store write that failed, and a pick is not lost to a cancelled report.** A write or delete
  that threw left the store behind the process for good; the next commit now writes every hold and removes every key no hold
  names. `ReportAsync` and `AbandonAsync` settle their pick only once they hold the pool, a pick whose commit failed leaves no
  lease behind, and `RecordingAgentSession` forwards an event that follows the terminal instead of throwing. The ACP door reads an
  `error` that is not an object as an error, and notes a `tool_call`, `tool_call_update` or `plan` update that lacks the member it
  is read by as unread.
- **The usage reading writes each request after the answer it depends on** (**D238**). Through 3.5.3 it wrote every request to
  the vendor's server before reading any answer, so a server that refused `initialize` was still asked the question. Now
  the question follows the answer to `initialize`, and an error answer to either ends the read as unknown
  (`not-signed-in` where the server says so, else `unrecognised-answer`) with the server ended.
- **`Microsoft.Data.Sqlite` is 10.0.14**, which carries the upstream fix for the connection-pool race that could hand one
  handle to two callers (dotnet/efcore#39008, fixed in 10.0.13). The SQLite factory still serializes the rent, for a consumer
  who pins an older patch; with the lock removed, 8 runs of the 200-round handoff test on 10.0.14 passed, and the lock's cost is
  not measurable. The SQLitePCLRaw bundle stays at its pin.
- **Every outdated dependency is current** (**D172**): `LLamaSharp` 0.30.0, `ModelContextProtocol.Core` 2.4.0, the ONNX Runtime
  managed half 1.31.1, and 10.0.14 for the `Microsoft.Extensions.*` band and `System.Security.Cryptography.ProtectedData`.
  A consumer that pins a lower patch of one of these meets NU1605 until it raises its own `PackageReference`, and an application
  that adds an `LLamaSharp.Backend.*` or an ONNX Runtime backend takes the matching version. No Lyntai member changed.
- **fal's documented behaviour is confirmed by a run on a funded account, with no API change.** `FalProvider` read
  `request_id`, `status`, `url` and `content_type`, `IN_QUEUE` and `COMPLETED`, and owner-and-app addressing for a sub-path
  model correctly; fal reports no cost on its own queue. A request whose input cannot be downloaded is accepted, polls
  `COMPLETED` with no `error` field and fails at the result fetch with `422`, so the render reports `Failed` there and
  `FalOptions.ErrorField` does not see it. The docs now say what was measured and what was not (`docs/generation.md` §3).
  A third run confirmed the rest with no default corrected: `IN_PROGRESS`, `queue_position` on a status read, a cancel
  (`202`, a request; one that lands polls `Failed` with `client_cancelled` through `ErrorField`), a video model, and an
  object-valued field through `JsonFields`. A fourth run read fal's per-request billing events: a request that fails at the
  model and a cancel that lands bill nothing, and a cancel that does not land bills the render, so `FalProvider` reports no
  cost on either and nothing changes; a second cancel form (`200`, then `Succeeded` at the poll and `499` at the fetch) is
  documented. Only the Hugging Face route is still unmeasured.
- **"You've hit your usage limit" and a spend cap classify as `RateLimited`**, so the router benches that account
  instead of reading the turn as an ordinary failure and asking it again. Both CLI agent doors read the failure
  from their own failure fields before any sentence, and the same sentences now decide a provider call and an
  agent turn (**D219**).
- **"Your workspace is out of credits" classifies as `RateLimited`**, so the router benches that account and
  advances instead of asking it again on the next call. Codex reports it without a status code or a reset time
  (`Internal error: Your workspace is out of credits. Ask your workspace owner to refill in order to continue.`).
  "Selected model is at capacity. Please try a different model." stays `Failed`: it is the model's, so the
  host is not benched and another model on it is still asked.
- **The packaged README is a landing page, and the reference moved to `docs/guide.md`** (**D197**). nuget.org
  renders the README for every package, so it now opens on what Lyntai is, a quickstart, the feature and backend
  maps and the package table, and its links are absolute — nuget.org resolves a relative link against itself.
  Every feature, its semantics and its sample are in the guide, unchanged.
- **Every package carries an icon, this changelog as its release notes, and tags for what it serves** —
  pgvector, ONNX, GGUF, MCP, ComfyUI and the rest beside the shared set.

- **Vector searches are faster, and a few memory writes cost less.** `SqliteVectorStore` searches in one pass
  and reads a payload for the winners only (about 3 times faster at 11,000 vectors), `InMemoryVectorStore` keeps a
  bounded top-k instead of sorting the collection, and `SqliteMemoryGraphStore` commits a batch of edges and
  touches once. Scores and results are unchanged. `InMemoryVectorStore` now copies the vector it is given, so
  changing a reused buffer afterwards no longer changes what is stored.
- **The SQLite vector store searches a binary column, and the database is larger** (**D229**). A migration adds
  `lyntai_vector.vector_blob` and fills it for every stored vector, a vector is written as floats beside its JSON
  text, and a search scores the floats: recall over 11,163 vectors fell from 1,256 to 339 ms at the median, with
  every score and hit rate unchanged. The text is still written so an older build reading the same database scores
  what it did, which costs disk (64.8 to 88.6 MiB there) and ingest time (48 to 63 s). The migration runs the backfill
  once, when it applies. The Postgres store is unchanged.
- **A count cap no scope reaches costs what `MemoryEvictionPolicy.Manual` does.** The keyword store used to sort the
  whole scope on every write to find what to evict; it now counts the scope and deletes only the excess, with the same
  survivors. `CountCap(int.MaxValue)` ingested 11,163 writes in 111 s against `Manual`'s 114 s (596 s before). A scope
  at its cap pays for deleting one entry per write, as before. The statement is shared with the Postgres store, whose
  memory-store contract passes on it.
- **The Postgres graph store commits a batch of edges and a write-back's touches and edges once**, so a failure
  partway leaves none of them where it used to leave the statements that had run, and a linked write is about three
  times faster (about 54 to 18 ms at the median over several thousand entries; a write-back about 137 to 33 ms).
  `LinkManyAsync`, `LinkAsync`, `TouchAsync` and a write-back's touches and edges are one transaction each, with the
  review log outside it and last, as before. Concurrent batches write their rows in one order (touches by node id,
  edges by `from_id, to_id, kind`), so two batches over the same rows listed in opposite orders do not deadlock.
- **The SQLite graph store's `TouchAsync` applies a batch whole or not at all.** It committed each touched row on
  its own, so a batch that failed partway kept the touches that had run; it is now one transaction, as the store's
  other batch writes are.
- **A `TimeProvider` the application registers now drives a bridged provider's stream inactivity window.** A host
  that registers one (a fake clock in a test, say) sees `BridgeProvider` arm its inactivity window on it, as
  `AgentAccountPool` and the retry decorator already wait on it; with none registered the window runs on the
  cancellation source's own timer, as before. The deadline of a non-streaming call is unchanged.
- **The agent-session reference has its own document, and the Dreaming how-to lives with its sample.**
  `docs/agent-sessions.md` holds what `docs/guide.md` said about `IAgentSession` (the guide keeps a paragraph and a
  link under the same heading), and `samples/Lyntai.Dreaming/README.md` holds the recipe `docs/memory.md` carried.
- **The file graph store's journals are schema 2** (**D407**). A journal this release creates or compacts says so, and one 3.5.3
  wrote is raised before an end's or a confirmation's line joins it, so 3.5.3 refuses the journal with an `InvalidDataException`
  rather than misreading it. Every journal 3.5.3 wrote still loads.

### Added

- **A graph store can delete an entry only while it reads as judged** (**D410**). `IConditionalDeleteMemoryGraphStore`
  (`DeleteIfUnchangedAsync`, and the `Unchanged` rule it applies) is held by all four shipped stores, and the graph engine's prune
  under a derivable age policy deletes through it, so a write landing after the prune judged an entry that changes what it judged
  keeps it: a touch of it, a link from it that connects, a remember anywhere in the engine (which moves every other entry's ages).
  On Postgres a write still in flight on the engine keeps it too. A host's own store without it keeps the unconditional delete.
- **Dreaming is available as a host recipe** in `samples/Lyntai.Dreaming` (**D398**). Approve individual
  refinements and two-way associations, revise earlier summaries and select short rules for context.
  Call `DreamAsync` to group without embeddings and check claims before review, and a fold's reasons whenever it
  deletes its originals.
  Both lenses rank matching refinements alongside originals. Open a refinement to read its sources.
  Contradictions are rejected. Unsupported claims carry a visible intuition mark and a proposal
  date. Review an intuition after new evidence, a wrong answer or direct feedback. Read the
  dated outcomes with `snapshot.Score()` and rebuild dependent summaries on the next dream.
  Direct links need no explanation and keep their separate allowance on `wander`.
  A dream runs over what was added since the last one: the default `DreamRecipe.Incremental` brings each new
  entry beside its three nearest read neighbours, so a dream's cost follows what was added rather than the size of
  the memory. `DreamOptions.Check` defaults to `Soft`, which rejects only a contradiction or a misattribution and
  lets a summary leave details out; `Hard` and `Off` remain settings, and `Off` refuses a fold that deletes
  originals. `DreamArrangement.Blend` lets a page give a place to the other lens's ranking, for example a `wander`
  page opening with lookup's top hit. `DreamGraph.AssociationsOf` lists a hit's dreamed links with their text, and
  `DreamSourcePolicy.Related` supplies the links notes and events lack. The recipe stays experimental: no dream has
  been shown to beat the originals.
  Originals remain searchable by default. An explicit destructive fold removes supporting records and
  gives up undo. See `docs/memory.md` for the calls and the host's withdrawal responsibilities.

- **A graph engine reads through a lens chosen per call; `lookup` and `wander` are built in** (**D391**). `MemoryLens` names the
  channels, ranking, traversal, hops and learning of one reading, registered with `UseGraph(lenses:)` and chosen by
  `MemoryQuery.Lens`, `MemoryExpansion.Lens`, `MemoryWalkOptions.Lens` or `MemoryViewQuery.Lens`. `lookup` reads the lexical and
  semantic channels with no hops, ranked by the channels alone, and changes nothing it reads; `wander` returns the hits and
  expands along every kind but `resembles`, learning only from an expansion a caller chose. No lens is the engine's own read,
  unchanged. `UseGraph` gains the optional parameter, so a caller compiled against it recompiles.
- **The memory tools and the composer read through an optional lens** (**D391**). `AddMemoryTools` gains `recallLens`,
  `expandLens` and `lookupTool` (a `{prefix}_lookup` tool on `lookup` that gives each item's vector similarity, so a model can
  read "nothing close"); `UseMemoryComposer(name, lens)` composes through one, `lookup` leaving memory unchanged. The recall and
  expand tools render how an association was reached (`reach`: `steps`, `from`, `via`).
- **A chosen expansion can strengthen the edge it came by** (**D392**). With `MemoryLearning.StrengthenWalkedEdge` on a lens (off
  by default), an expansion a caller chose of an entry reached along an edge (`MemoryExpansion.Via`, the item's `Reach`) adds
  weight to that edge, where it exists; a walk passes each seed's reach, and its default selector strengthens nothing.
- **A walk can share its items among edge kinds** (**D391**). `MemoryWalkOptions.KindShares` (off by default) caps the share of a
  walk's bound each kind may fill, by the kind an item was reached along, so one kind every entry has cannot crowd out the rest;
  direct hits are never capped.
- **Similarity linking can limit hubs** (**D393**). `SimilarityLinkingOptions.HubLimit` (off by default) links a pair only when each
  is among the other's k nearest (`MemoryHubLimit.MutualNearest(k)`), or stops linking an entry that already has n similarity
  edges (`MemoryHubLimit.MaxIncoming(n)`). `IMemoryLinkingReader` gains the two reads they make: an entry's edges and its nearest
  neighbours by stored vector.
- **The vector channel can correct for hubs** (**D396**). `SemanticSeedOptions.HubCorrection` (off by default) ranks a candidate by
  `2·cos(q,x) − r(x) − r(q)`, so an entry close to everything stops outranking one close to the query alone; on, its relevance is
  that score rescaled into [0, 1], and it needs a vector store that reads stored vectors back.
- **A store's edges can be re-linked after its linking configuration changes** (**D395**). `IRelinkableMemory.RelinkAsync(taskKey,
  scope, kinds)`, on the graph engine and a blend, removes the named kinds' edges and runs their policies over every entry again,
  probing similarity from stored vectors with no embed, so a new floor, a thread key or an added policy applies to what was
  written before it. It needs the vector index, never an embedder, reads every stored vector before removing an edge, and refuses
  `resembles` over an index that cannot hand a vector back. It never touches an entry, an app's link or a write's declared one, and
  re-links the write-order kinds for a whole task only, since their pairs can cross scopes.
- **Writes are linked in sequence, and a write can declare its own links** (**D394**). `SequenceLinkingPolicy`, registered by
  default (`AddMemorySequenceLinking` configures it), links each write to the one written just before it in its scope — that
  entry `precedes` it and it `follows` that entry — without slowing anyone's forgetting. The engine's own read does not walk
  those edges (`KindWeightedTraversal.Default`, every kind but `MemoryEdgeKinds.Adjacency`); `wander` does. `MemoryWrite.Links`
  (`MemoryDeclaredLink`) writes "this reminded me of X" the moment the entry is stored, refused for a reserved kind or an entry
  of another task, and holds or fails the write as a relation does. `MemoryLink.Inbound` lets a linking policy write an edge into the written entry. `ThreadLinkingPolicy`, also
  registered and inert until `AddMemoryThreadLinking(new ThreadLinkingOptions { Key = "thread" })` names a metadata key, links a
  write to the previous one carrying the same value under it, so a conversation runs through interleaved writes.
- **A traversal policy sees how connected the entry it reaches is, in the edge's own kind** (**D397**).
  `GraphNeighbour.KindDegree` and `MemoryTraversalEdge.ToKindDegree` count the edges of that kind leaving the reached entry, so
  a policy can let a hub arrive later without counting other kinds against it. The shipped traversal does not use it. **A host's
  own `IMemoryGraphStore` fills `KindDegree`.**
- **An item reached by traversal says how far, from where and along what** (**D389**). `MemoryItem.Reach` (`MemoryReach`) is null
  on a direct hit; on a recall's hop candidate, an expansion's neighbour and a walk's arrival it gives the steps from the nearest
  hit, that hit, and the last edge's source entry, kind and stored weight, so a caller tells an answer from an association.
- **Traversal is a policy that chooses which edge kinds a walk follows and weighs them** (**D388**).
  `IMemoryTraversalPolicy` (`Lyntai.Memory.Traversal`) gives each walk level its store read and weighs each reached edge; the
  shipped `KindWeightedTraversal` takes a weight per kind (zero leaves a kind unwalked). The engine resolves one from the
  container, or `GraphMemorySeams.Traversal`. A traversal given weights lets each kind bring up to the limit before it weighs
  them, so a heavy kind cannot crowd a lighter one out of the read; the default (`KindWeightedTraversal.Default`) walks every
  kind but the write-order ones, cut to the limit by stored weight as a walk always was.
- **A graph memory engine can choose its seed channels from the container** (**D381**). A new `UseGraph` overload takes
  `Func<IServiceProvider, IEnumerable<IMemorySeedSource>>`, called when the engine is built, so one engine can seed from the vector
  channel alone (`sp => sp.GetServices<IMemorySeedSource>().Where(s => s.Kind == MemorySeedKind.Semantic)`) while another keeps every
  registered channel; the instance overload could not name the vector channel, which the container builds. A choice that finds no
  channel throws when the engine is built. No existing registration changes.
- **A channel's rank carries the value the channel ranked by** (**D382**). `MemorySeedRank.Relevance` (nullable) is set by the graph
  engine on every rank, so an explaining recall's `Candidates` and a ranking policy's `MemoryCandidate.Ranks` read the vector channel's
  cosine to the query, a model-free hint that nothing stored is close in meaning; the text channels report a normalized rank position.
  The library fixes no threshold.
- **A run kept across turns on the `claude` CLI door** (**D375**). `AddClaudeCliAgentSession`'s provider is also an `IAgentRunProvider`:
  one `claude -p --input-format stream-json` process with stdin held open, a user line per turn, each turn ended by its own `result`, and
  `SessionId` known from the first turn. `StopAsync` sends the CLI's interrupt; the turn ends failed with the new
  `AgentRunSubtypes.Cancelled`, and the next turn runs on the same process. A word on a busy run is refused `run-busy`, and the door offers
  no steer and no woken turn; it states `kept-run` and `keeping-stop` supported for claude 2.1.281 and `queued-words` unknown. On the
  one-turn session too, a result an interrupt cut now reads `cancelled`, and an aborted partial message yields no event.
- **A durable generation job's backend render can be cancelled, and a queued stage can bound its polling** (**D369**, **D370**).
  `GenerationJobCancellation.CancelAsync(queue, providers, jobId)` cancels the job, then asks the backend holding its submitted operation
  to cancel it (cancelling the job alone still leaves the render running). `GenerationPipelineJobOptions.MaxPollDuration` (null,
  unbounded, by default) fails a stage polled that long since its submission, naming the operation; a stage checkpointed by an earlier
  build stays unbounded.
- **`IIdempotentUsageTracker` records a spend once per key** (**D371**), with `PruneRecordKeysAsync` for the host; the in-memory,
  SQLite and Postgres trackers implement it (new table `lyntai_usage_record_key`, migration `M202611151020_UsageRecordKey`).
- **An MCP tool's image can reach the model** (**D354**). `McpToolset.FromClientAsync(client, new McpToolsetOptions { MaxImageBytes = … })`
  attaches each image block at or under the cap, and the tool loop hands the images to the model on one user turn after the turn's tool
  results (on the prompt protocol, on the observation's own turn). The line naming each block stays in the text, an image over the cap is
  that line alone, and audio and blobs stay lines; the default, `0`, is today's text-only behaviour. A host's own tool does the same by
  implementing `IAttachmentTool`, returning a `ToolObservation`; `GatedToolResult.Attachments` is empty when a guard rewrote the text.
- **`IConditionalKeyValueStore`: insert-if-absent beside `IKeyValueStore`** (**D356**). Every shipped key-value store implements
  `SetIfAbsentAsync`, and `EnvelopeSecretVault.GenerateMasterKeyAsync` uses it, so two processes generating a master key over one store
  agree on one and the other throws `InvalidOperationException`, where through 3.5.3 the second stranded the first's secrets. A host's own
  store without it keeps the old path, so generate from one process; a store that wraps another must forward the capability.
- **`HttpModelOptions.MaxTokensField` and `AppendVersionSegment`** (**D351**), both null by default, when the provider sends the same
  bytes as before. `MaxTokensField` names the JSON member the cap travels in, such as `max_completion_tokens`, which OpenAI's reasoning
  models are documented to require (not measured here); a blank name or another member the body writes is refused at registration.
  `AppendVersionSegment = false` uses `BaseUrl` verbatim for chat, embeddings, rerank and the models listing (`…/v1beta/openai`), and
  `true` always appends `/v1`; either beats the Azure `/openai/v1` rule, and an Ollama root still composes the native provider.
- **A steer on a kept run** (**D347**). The protocol door's run is an `IAgentRunSteering`: `SteerAsync(words)` sends `_session/steering`
  where the agent's open states `_meta.steering.supported`, and answers `Injected` (taken into the running turn at once, which goes on
  to its one end), `PromptRequired` (no turn ran: send the words with `SendAsync`), `StartedNewTurn` (read as a woken turn), `Refused`
  or `Failed`, never a throw. The door states `steering` supported for claude-agent-acp 0.84.0 on a run.
- **A child agent as a session of its own, on the host's option** (**D346**). `AddAcpAgentSession(childSessions: AcpChildSessions.ClaudeAgentAcp)`
  declares AIR's `nativeSubagentSessions`, and a child then arrives as `ChildSessionStarted` (its id, name and task), its own events as
  `ChildSessionUpdate`s carrying that id and never the session's answer, and its end as `ChildSessionEnded`; the door states
  `child-sessions` supported, recorded by a host against claude-agent-acp 0.79.0. **The spawning call then leaves the session's
  stream.** The default declares nothing and keeps the `ParentCallId` stamp (**D343**).
- **A device-code sign-in** (**D345**). `ProviderLoginRequest.DeviceCode` asks for the program's device-code flow, where a code and an
  address are printed for a person to open on another device: the Codex provider and its agent door run `codex login --device-auth`, read
  from codex 0.169.0's own usage text and not run here, and the Claude ones refuse it before a spawn, since `claude auth login` (2.1.325)
  has no such flag. Through `IAgentAuthSource.LoginAsync` the code reaches the host's `onOutput` while the login still waits.
- **A provider-neutral session context, a rendering port and a bounded head** (**D344**). `SessionContext` is an immutable, append-only log of
  typed entries (`Work`, `Decided`, `Found`, `Standing`, `Tree`), each with an id a later entry may supersede; nothing is deleted and no model
  writes it. `IContextRendering` states what a provider's door can be handed and renders the context in a `ContextForm`: `Resume` (the
  conversation's own token plus the host's entries since a position, as words, only where `AgentHandover.Decide` allows it), `Prompt`
  (`ContextHeadComposer`, a bounded head that generalises `AgentBriefComposer`, plus the files that hold the rest, the floor for an agent
  that takes no conversation in) and `Seed`, the main path: a provider's `IConversationSeedWriter` writes the host's recorded turns, tool
  calls and results (`SeedConversation`) and every live entry, as the host's words, in its agent's own resumable format, and the host places
  the files and resumes under the id. A writer states `Unknown` until its provider's test resumes one on the real agent, and
  `SeedWriterConformance.Check` is the test every writer calls: pure, files relative to the agent's home, read back equal.
  `StandardContextRendering` is the implementation a door without its own needs; its `ReadBack` maps a turn to one
  agent-claimed where-it-stands entry. A prompt a rendering composed is never recorded as the host's words. **No vendor's writer ships yet.**
- **A graph memory recall can find an entry by its identifier, say how strong the hit is, return the matching passage, and refuse an
  entry too long to read** (**D377** to **D380**). `AddMemoryIdentifierSeeds()` registers `IdentifierSeedSource`: an identifier-shaped
  word of the query (`D123`, `ABC1d`, `ISSUE-42`) is looked up alone, and an entry that holds it whole and in the same case leads the
  recall, the entry about it (headline, then shortest) above one that cites it. A new `IMemorySeedSource.Pins` (default `false`) is how a
  channel asks for that. `MemoryItem.Score` is how much of the query the entry covers, 0 to 1, weighted by how rare each word is among
  the recall's candidates, so it means the same in every recall, where `Relevance` is a rank position. `MemoryDetail.Matching` returns
  `MemoryItem.Span` (the passage, its start and the content's length) of about `MemoryQuery.SpanChars` (400) in place of the content, and
  the character budget prices it. `GraphMemoryOptions.MaxContentChars` (default none) refuses a longer write, and `MemoryChunks.Split`
  cuts text into parts that each fit. All of it is off or null until asked for, and no existing recall changes.
- **A conversation another client holds is a stated outcome, the Codex exec door carries a sandbox word and an effort, and an account's sign-in
  has an optional ability** (**D340**–**D343**). `AgentFailure.Conflict` (`AgentConflict.ConversationHeld`) is set by the protocol door
  when `codex-acp` refuses an open with `data.reason` `thread_active_writer`; the kind stays `Fatal`, so the retry decorator never resends
  over a live writer, and the open ends `NeverSent`. On the Codex exec door `AgentSessionOptions.PermissionMode` is one of
  `read-only`, `workspace-write` and `danger-full-access` (sent as `--sandbox`, ahead of the tool policy's mapping) and `Effort` one of
  `minimal`, `low`, `medium`, `high` and `xhigh` (sent as `-c model_reasoning_effort`); any other word, an approval word included, refuses
  the turn before a spawn, and the door states both abilities `Supported` where they were `Unsupported`. `IAgentAuthSource`, found by type
  test on a CLI provider, reads whether an account is signed in and starts its sign-in under the account's home with the commands the
  inference provider already drives, handing each line the program prints to the host while the login waits; a refused account or a failed
  program is a value. The new abilities `sign-in` and `child-sessions` are stated by every door (`AgentAbilities.All` gains two members),
  the second `Unsupported` everywhere with the claim naming where a child's work shows instead, `ParentCallId`.
  **A host's own provider adds a claim for each of the two.**
- **`LyntaiOptions.ToolLoopMaxCallsPerTurn`** (default 32, `LYNTAI_TOOL_LOOP_MAX_CALLS_PER_TURN`) bounds the calls one native tool-loop turn runs (**D256**).
  Through 3.5.3 a turn of N calls ran all N. A call past the cap is not run and is answered with an `error:` observation, so the transcript
  keeps a result per call id; below 1 means no cap, and the prompt protocol, which makes one call a turn, is unchanged.
- **`MemoryWriteToolOptions.MaxRefs`** bounds how many refs one call of the remember tool may list in each of `supersedes`,
  `disputes` and `amends` (default 20), each costing the engine a store read.
- **A task's patched status is the new `AgentTaskUpdated(TaskId, Status)` event, and a backgrounded command's output file is named
  while it runs** (**D254**). The Claude door yields `AgentTaskUpdated` for each `task_updated` that states a `patch.status`, in the
  agent's word; it is not an end, so a command the binary killed after the turn with no `task_notification` after it is updated
  `killed` and not ended. A backgrounded command's result (`tool_use_result.backgroundTaskId` and the sentence `Output is being
  written to: <path>.`) now yields `AgentTaskOutputFile` at the result, where it was named only at the end; a result without both
  yields none.
- **A subagent's start and end carry the lineage the agent stated, and a task names its output file** (**D253**). No `ChildStarted`
  or `ChildEnded` event is added (**D245**): a subagent is the `AgentTaskStarted` of Kind `local_agent` and the `AgentTaskEnded` of
  its task. `AgentTaskStarted` gains `ParentTaskId`, `Depth` and `SubagentType` (the Claude door's `parent_task_id`, `spawn_depth` and
  `subagent_type`, null where a frame states none), and `AgentTaskEnded` gains `CallId`, the call its start named, so an end is
  keyed by the call its start and the child's own `ParentCallId` events are. The new `AgentTaskOutputFile` event names the file a
  task's output goes to, once per task and path, where a frame states it: the Claude door's `output_file` (on the start, else
  before the end) and a kept run's `outputFilePath` on a spawn, progress or state frame. The library reads no file.
- **The turn a task wakes, and background work read until it ends, on a kept run** (**D251**). `IAgentRun.WokenTurns` yields each
  turn the agent starts by itself, an `AgentRunTurn` of origin `Woken`, which ends only after the host's `AgentRunOptions.WokenTurnQuiet`
  of silence (no default, subtype `quiet`; a call it made left open or a request held is not silence), so a run with no bound never
  ends one itself. `SendAsync` is refused, `run-woken-turn`, while one runs. A run declares AIR's `asyncTasks` at `initialize`, and the
  frames for backgrounded work are `AgentTaskStarted` and `AgentTaskEnded` events: one that arrives while no turn runs begins the
  next turn to start, so the ending that woke a turn leads it. `OpenRunAsync` takes the `AgentRunOptions`; `IAgentRun` gains
  `WokenTurns` and `AgentRunTurn` its `Origin`.
- **A word taken mid-turn on a kept run** (**D251**). `SendAsync` on a busy run whose door states `queued-words` `Supported` sends a
  second prompt, which the Claude agent queues and folds in at its next step. The earlier turn then ends `Ok` with subtype `folded`
  (`AgentRunSubtypes.Folded`, every usage count the agent sent 0) and the later turn owns the rest of the work; an earlier prompt
  that did its work first is an ordinary turn. `StopAsync` returns false and sends no `session/cancel` while a word is on its way,
  since the agent would keep the word and drop its answer. `SendAsync` is refused as a turn, `run-request-held` (`AgentRunSubtypes.RequestHeld`),
  while a permission request is held for the host.
- **A run kept across turns on the Claude protocol door** (**D251**). A provider that is also an `IAgentRunProvider` (found by type test;
  `IAgentSession` gains no member) opens an `IAgentRun`: one agent process, one `initialize` and one `session/new`, then a turn per
  `SendAsync`, each the one-turn stream with exactly one `SessionEnded`. `StopAsync` sends `session/cancel` as the one-turn door does,
  `DisposeAsync` closes stdin, and a run whose open failed (or was refused before a spawn) is already over, the typed failure in `Ended`:
  nothing throws and the library never repeats an open. The process's inactivity window counts only while a sent turn runs. Register
  it with `AddAcpAgentSession(..., keptRun: AcpKeptRun.ClaudeAgentAcp)`, which needs a runner that can pause its window. Six abilities
  (`kept-run`, `queued-words`, `keeping-stop`, `model-reask`, `replay-told`, `repeatable-open`) are stated on every door: the Claude
  protocol door states the first two `Supported` and the others `Unknown`, the one-turn CLI doors and HTTP what their records show.
  **A host's own provider adds six claims** (`AgentAbilities.All` gains six members).
- **`TextDelta` carries the id of the message that said its words.** `TextDelta.MessageId` is the stream-json `message.id` of the frame
  that carried them: a streamed delta takes the id its `message_start` stated, a whole message (the session's own, or a subagent's)
  its own `message.id`. It is null where the frame states none, and never made up or carried over from an earlier message. Other
  doors leave it null.
- **The Claude door reads its init as `AgentLoaded`, reads an answer that arrived whole, ends a clean exit with no result frame, and
  carries `default`** (**D252**). The new `AgentLoaded` event follows the `SessionStarted` of the `system/init` frame with the tools,
  MCP servers (name and the agent's word for state), skills and plugins it lists. An own assistant message whose words no stream
  delta carried now yields them as a `TextDelta`; one that was streamed yields none. A process that exits 0 after an assistant
  message with no `result` frame ends the turn `Ok` with subtype `no-result-frame` and the last text, where it was a failed
  `no-terminal-event` turn; an unanswered tool call or an API-error message still fails it. `PermissionMode` accepts `default`.
- **A host states its own policy for a version the library has not validated** (**D236**). `AgentUsageReadingOptions.VersionPolicy`
  takes an `IAgentUsageVersionPolicy`: whether the binary is asked its version, and, given an `AgentUsageVersionQuery` (the
  provider, the account, the version read and whether the library validated it), whether the vendor's server starts. The default
  is `AgentUsageVersionPolicies.ValidatedOnly`, the behaviour a read always had; `AnyVersion` starts the server on whatever is
  installed, with no version probe. The reading gains `Version` and `VersionValidated` (null under `AnyVersion`, which reads
  none). The descriptor's `usage-reading` claim and validated versions are the same under every policy, an answer the reader
  does not recognise is `unrecognised-answer` under every policy, and a policy that throws reads `version-not-validated`.
- **An allowance reading carries what the server stated** (**D237**). `AgentAllowanceWindow.UsedPercent` is a `double?` kept as
  written, with a `UsedStep` (1 for `23`, 0.1 for `23.5`; null in exponent form) and a `Scope` (null for the account's own limit). A
  window stating a use or a reset is kept in part, and one stating neither is left out. Claude's `seven_day_<scope>` windows and
  Codex's `rateLimitsByLimitId` limits other than the own one read as scoped windows; a fractional Codex percent is now a reading
  where it made the whole reading unknown. The reading gains `Limits` (Claude's `limits[]` rows by kind and scope, never their
  severity) and `LimitId` (Codex's name for the own limit). `HasRoom` reads the account's own windows only, so a full model-scoped
  week no longer reads as no room. A value present that the reader cannot recognise still makes the reading unknown. A limit
  row's `scope` is a string or an object naming a model and a surface, as the installed Claude server sends it: the row's `Scope`
  is the model's id, with its `ScopeName` and the `Surface` beside it, and an object naming neither is the account's own limit.
  A model the server names by its display name only (its id null) is kept with a null `Scope` and its `ScopeName`, and a limit
  row the reader cannot read is left out of `Limits` while the windows and the other rows are still read (**D250**).
  A second Codex limit is SOURCE-DERIVED; its shape on a signed-in account is not established.
- **A host names where the usage server runs and what it is told of its client** (**D238**). `AgentUsageReadingOptions`
  gains `WorkingDirectory` (a function of the account: a fully qualified path, or null for the fresh folder removed after the
  read; a named folder is created when absent and never removed or emptied, and a path that is not fully qualified reads
  `account-refused` before a spawn), and `ClientName` and `ClientVersion` (default `lyntai` and `1`, refused at
  `AddAgentUsageReading` when empty, over 64 characters or holding a control character). Codex's `initialize` carries the
  client, written by a JSON writer; Claude's control request carries none and ignores both. The vendor keys project state by the
  folder, so `docs/guide.md` says it is a project to it.
- **A permission mode, an effort and plugin folders are options a door carries or refuses** (**D244**).
  `AgentSessionOptions` gains `PermissionMode`, `Effort` and `PluginDirectories`, and `AgentAbilities` the abilities
  `permission-mode`, `effort` and `plugins` (so every door states three more). The claude door renders `--permission-mode` for the
  words its `--help` lists, `--effort` for its levels and `--plugin-dir` per fully qualified folder, and refuses any other word
  before a spawn, naming the set; a mode beside `SkipAllPermissions` is refused, and a named mode replaces the tool policy's own
  gate (the `acceptEdits` mapping and the read-only write-tool denial) while the deny lists stand. The codex and HTTP
  doors state all three `Unsupported`, and the protocol door states plugins so. `AgentPick.Apply` now sets `Effort` from the pool choice's, so a choice that names an
  effort is refused by a door that does not carry one. The word set is from claude 2.1.319's `--help`; that `bypassPermissions`
  equals `--dangerously-skip-permissions` is not stated there and is not claimed.
- **A prompt's delivery is what its turn showed after the write** (**D248**). The protocol door announces the session before it
  writes the prompt, so a turn that died right after the open read `Taken` with the prompt unread; it now reads `NeverSent`, and
  a retry resends the prompt instead of resuming. A session start counts toward `Taken` only on a door that announces it after
  the write (both CLI doors, unchanged), and the agent's own answer to the prompt, even an error, counts on the protocol door.
  `SessionEnded` gains `Turn`, an `AgentTurnEvidence` of whether the door saw the write complete (null for a CLI door, which hands
  the prompt to the child at its spawn) and, by `AgentShownKind`, which kinds of event followed it. `AgentDelivery` is unchanged.
- **A session start says whether the agent announced it** (**D245**). `SessionStarted` gains `Announced`: true for the agent's own
  start (Claude's `init`, or a first frame naming no subtype; the protocol door's open answer; Codex's thread start) and for a
  start a host builds, false for a later Claude `system` frame that only carries an id the reader had not seen. A door still
  yields one start per id.
- **The protocol door states the context figures its updates report** (**D245**). A `usage_update`'s `used` and `size` are a
  `ContextReading` (`UsedTokens`, `WindowTokens`, `MeasuredAt`), each null when the agent did not send it and never inferred;
  it is a new `AgentStreamEvent`, beside the token counts of `UsageReading`, and counts as usage toward a turn's delivery.
- **A child's words carry the call that spawned it** (**D245**). `TextDelta` and `Thinking` gain `ParentCallId` (null on the session's
  own). The Claude door's reader, which dropped a subagent's text and read no thinking, yields one of each per block of a subagent's
  complete message with the parent, and never a plan, usage tick or fallback text of the session's. `docs/guide.md` states how to read
  a child's start and end from events that already exist; no child event is added.
- **The protocol door keeps a child's stamped lines apart** (**D245**). A `tool_call`, a `tool_call_update` and a message chunk carrying
  `_meta.claudeCode.parentToolUseId` (what `claude-agent-acp` stamps on a child it did not declare as a session) carry that call as `ParentCallId`, as
  the Claude CLI door's do; a stamped chunk is not the session's answer text. Declaring child sessions at `initialize` is not done, since the
  adapter then removes the spawning call from the parent's stream.
- **An unread frame leaves a bounded trace** (**D245**). `SessionEnded` gains `Unread`, an `AgentUnreadFrame` (type, subtype, an exact count and
  the first frame as written, cut to 512 characters) for each kind of frame no reader case took, at most 16 entries (a later new kind is dropped whole),
  on both CLI doors and the protocol door. The readers stay tolerant and add no event; a frame turned into an event is not listed, and neither is a
  known one that carries nothing a turn reports (a streamed message's envelope, `turn.started`, an ACP `available_commands_update`). A sample is the
  agent's own text and may hold what it was asked: a host that logs it decides who reads the log.
- **The Claude door states a turn's own report: denials and usage by model** (**D245**). A result's `permission_denials` is one
  `AgentToolDenied` per denied call (the tool, its call id, and the reason where the field gives one, else null), and its `modelUsage` is an
  `AgentModelUsage` of `AgentModelUsageEntry` rows (each model's tokens and context window, the session's model marked, a subagent's and the
  harness's own left as the rows they are), both before the terminal. `UsageFinal.Model` keeps its meaning and no cost is carried.
- **The protocol door carries a permission mode and an effort** (**D244**). A mode is set through `session/set_mode` with an id the open's
  `modes` answer offers, an effort through the config option of category `thought_level`, as the model is set (**D243**): the agent's
  answer decides, a refusal, an agent that offers no such id or option, or an error ends the turn before the prompt as `option-unsupported`
  with `NeverSent` and holds nothing against the model, and a value the agent already has is not set again. The door states
  `permission-mode` and `effort` `Unknown`, `Negotiated` (they were `Unsupported` before this entry), so a turn naming one reaches the agent.
- **A turn's own variables** (**D244**). `AgentSessionOptions.Environment` (a null value removes a variable the child would inherit) and the
  ability `environment` start the CLI and protocol doors' child with them, over the registration's environment and beneath the account's, so a
  pool's account home and keys still win; the HTTP door states it `Unsupported`. A name no environment can carry, or a value with a control
  character, refuses the turn before a spawn (`environment-invalid`, naming the variable and never a value). A value is a secret: not argv, a
  log line or an event, and `AgentSessionOptions.ToString()` lists the names only (it had printed every member).
- **The protocol door states what the open offered** (**D245**). A new `AgentOffers` event, yielded after the agent's open answer and before any
  set or the prompt (and on a turn that is then refused too), lists each config option the agent offered (`AgentOfferedOption`: category, id, current
  value, values) and each mode (`AgentOfferedMode`) with the current mode, every list cut to 25 and `Truncated` saying so. An open that offers
  nothing adds no event. It is the open's, not the agent's answer to the prompt, so it never counts toward delivery; a host that matches
  on the first event of a protocol turn now meets it before `SessionStarted`.
- **Every allowance report is an event** (**D246**). A new `AgentAllowanceReport` is yielded for each Claude `rate_limit_event` frame, allowed or
  rejected, and for the protocol door's `_claude/rateLimit` update: the report's standing in the agent's own word, the window as `AgentAllowanceWindow`
  states one (the five-hour and weekly windows with their length, a model's week with its scope, any other window by the agent's word and no length,
  its reset when stated), the spend limit it names, and the overage state (`IsUsingOverage`, `OverageResetsAt`). A rejected frame still ends a
  failing turn as before, an allowed one clears no held rejection, and a report never counts toward a prompt's delivery. The window's use is
  carried when the report states one: the frame's `utilization` is a fraction from 0 to 1 (a consumer's recorded frame, 2.1.287), read as a
  percent with its step (0.88 is 88, step 1), from the window's own entry among the report's `unifiedWindows` and else the report's own. The
  report also carries the agent's `OverageStatus` and `OverageDisabledReason` as written.
- **An owner action says which action, and an access failure keeps its two readings apart** (**D246**). `RestrictionRecovery`
  gains `Reason` (`OwnerActionReason`: `Refill`, `SignIn`, `Grant`, `Configure`, `Unknown`), set only from a field: Claude's
  `billing_error`, an HTTP 402 or a named credit code read as a refill, a refused model (`model_not_found`, or the protocol door's own
  refusal) as a configuration change, and the same facts read from a sentence leave it `Unknown`. The pool stores it with the hold, and
  a hold stored without one reads as none said. `AgentFailure` gains `AccessReadings`, an `AgentAccessReadings` of what a field the
  door defines stated (`ByField`: the protocol's authentication-required code is `AccessReason.SignInAgain`, a 401 and codex's
  `unauthorized` are `CredentialRefused`) and what the words implied (`ByWords`), each null when it said nothing. There is no winner,
  and `Kind` stays what the fields decided. No Claude `error` category and no 403 states which, so those readings are null.
- **A limit names its window, and a stated reset keeps its parts** (**D246**). `AgentRestriction` gains `Window` and `Scope`, the
  door's own words (a rejected Claude frame's `five_hour` and `limitScope`). `RestrictionRecovery` gains `Stated`, a
  `StatedRecoveryParts` beside the resolution in `At`: the shape (`StatedTimeShape`: a moment, a date and time, a weekday and time, a
  time of day, a wait), the date, weekday and time as written, the zone as the sentence named it or as the clock's local zone stood
  in (`ZoneNamed` tells them apart), and the wait; a host with its own policy for a time that has passed re-resolves from them. A
  sentence naming a zone the machine lacks is a `Unknown` recovery with the parts kept, where it was no recovery at all. A
  `Retry-After` carries its wait or its moment the same way. `ClaudeAgentSession` and `CodexAgentSession` take an optional
  `TimeProvider` in a new constructor, which the DI registration fills from the container, so the clock a sentence's time of day is
  read against is the host's; the earlier constructors are unchanged.
- **The restriction rules are public over a snapshot the host stores** (**D247**). `AgentPoolReducer` is now a public static class
  whose operations map an immutable `AgentPoolSnapshot` (the holds and each removed id's highest revision, as plain
  `AgentHoldEntry` rows a host serialises itself and restores through `AgentPoolSnapshot.Create`) and an event to the next
  snapshot and an outcome (`AgentPoolStep<T>`): `Observe` a failure as a hold, `Admit` a seat over its covering scopes (`Covering`,
  with a door's allowance among them), `TakeSeat` against the whole applicable state with a lease token, `Succeed` and `Abandon` by
  that token, `Clear` by id and revision, and `Discharge` on an `AgentPoolEvidence` that names the hold's id, revision and subject
  key and the recovery kinds it answers. A lease is resolved only by the token that owns it, and a stale, foreign or unanswering
  observation discharges nothing. `AgentAccountPool` is rebuilt on the same operations and behaves as it did; the stored hold format
  is unchanged. The host keeps its own store and serialises its own writes.
- **A host's own CLI agent program runs under the library's turn rules** (**D249**). `CliAgentTurn.RunAsync` runs a program through
  the `IProcessRunner` as the library starts its own and ends the turn as the built-in CLI doors do, over an `ICliAgentLineReader` the
  host supplies: `Read` turns a line into events, and `ReadEnd` is told once when the output ends, with the exit code (0 on a clean
  end, else `ProcessRunException.ExitCode`), and may return the terminal. The turn keeps exactly one terminal (the first any source
  yields), makes a stall or a non-zero exit with no terminal the process fault, and stamps a failed terminal's delivery from what the
  turn showed. A clean end that no one ended is a failed turn, and a reader's terminal outranks the fault's default on a non-zero
  exit. The Claude and Codex readers implement the same interface, so the built-in doors run through the same path.
- **A permission request waits for the person when the host registers it so** (**D248**). `AddAcpAgentSession` and `AcpAgentSession`
  take `permissionWait` (`AcpPermissionWait`): the default `HalfTheWindow` is what the door always did, and `AsLongAsApproverHolds`
  makes a held request wait as long as the approver holds it, with the process runner told not to read the wait as a silent agent. The
  runner is told through a new optional pair on `IProcessRunner`: `CanPauseInactivity` (default false; the shipped `ProcessRunner`
  answers true) and an `ExchangeLinesAsync` overload taking an `InactivityPause` (default: not supported, as the live stdin is), whose
  `Hold()` stops the inactivity window and whose release starts it again from that moment. A maximum duration and the caller's
  cancellation are unchanged. The option needs an approver, and a runner that cannot be told refuses it when the session is first
  built from the container. A decorating runner forwards both members, or the runner under it reads as unable.
- **A scope dense in ended entries still returns its current ones** (**D241**). A `Current` or as-of recall dropped the ended
  entries after the candidate window was cut, so 100 ended entries matching a query better than 5 current ones returned none of the
  5. When a seed source fills its window and the reading drops some of what it returned, the engine now asks again with a window four
  times larger, up to the new `GraphMemoryOptions.WidenedCandidateLimit` (default 1000, 0 turns it off); a scope with no ended
  entries never asks twice and a `History` recall never widens. Candidates are ranked among the entries the reading admits, so an
  ended entry no longer shifts a current one's rank. A scope holding more ended matches than the bound still loses its current
  ones. No store changed.
- **The Claude CLI door reads background work as `AgentTaskStarted` and `AgentTaskEnded` events.** The agent's binary ends the work it
  backgrounded when the turn ends, so a `SessionEnded` never meant that work finished, and nothing said it had started. A `task_started`
  line now yields `AgentTaskStarted` (the task id, the agent's own kind word, its description and the call that started it; the last
  is also the `ParentCallId` of a subagent's calls), and a `task_notification` yields `AgentTaskEnded` (the id and the agent's status
  word). A task still open at the result is ended after the turn's one `SessionEnded`, which is an event and never a second ending. A
  task line announces no session and moves nothing the session owns. Seen with a backgrounded command and an asynchronous subagent
  only; a synchronous subagent and a failed task were not.
- **`ProviderVerdictClassifier.ReadHttpFailure` reads an HTTP response's own facts as an `AgentFailure`.** `FromHttpFailure` returns a
  verdict from the status and the body and never reads a header, so a `Retry-After` was lost and a 402 was not a credit hold. The new
  pure reader takes the status, the headers, the body and a `TimeProvider`: a 429 is a `Limit` whose recovery is `RetryNotBefore` from
  `Retry-After` (seconds or an HTTP date) and `Unknown` when it is absent, never defaulted; a 402 or a credit code is a `Credit` limit
  that needs an owner; 401 and 403 are access; 408, 5xx and 529 are transient, restricting the model when the envelope names its capacity
  and the endpoint otherwise; the envelope's string `code` and `type` are read before its sentence. A 2xx body is a failure only through
  its top-level `error` member, and a limit the model's own text merely quotes is never read (the result is null). A numeric `code` is
  not taken for a status. `FromHttpFailure` and the routers that call it are unchanged.
- **`AddHttpAgentSession(id, configure, httpClient)` makes a chat-completions endpoint one more agent provider, and `AgentDoorKinds.Http`
  names its door.** `ToolLoop` already yielded `AgentStreamEvent`s and one `SessionEnded`, but nothing described it as a provider. The
  registration adds a keyed `IAgentSession` and an `IAgentProvider` with one door, `"http"`, and no unkeyed session. Lyntai's own tool
  loop is the executor, over **one pinned route with no fallback**, so a retry is `AddAgentRetry`'s alone: the door sends each request
  once, where the one-shot provider resends an empty or malformed 200 body (**D352**). The door states what the loop
  measurably does: `system-prompt`, `disallowed-tools`, `read-only-gate` (a read-only turn is offered no tool) and `typed-failures`
  `Supported`; `resume`, `mcp-servers`, `steering`, `plan-events`, `live-usage`, `accounts` and `usage-reading` `Unsupported`; `model`
  `Unknown`, since whether the endpoint runs the id a turn names is the endpoint's. An option it cannot honour is refused before any call,
  and the evidence says a turn's prompt, system prompt and tool results go to the endpoint. A failed terminal's `Failure` is read from
  the response's own status, `Retry-After` and error envelope through `ReadHttpFailure`, a transport fault being `Transient`; `Delivery`
  is `NeverSent` only for a connection that never opened, `Taken` once any response arrived, and `Uncertain` after a tool ran or for a
  request that may have left unanswered. A cancelled call propagates and is never a failure. `docs/guide.md` says how to compose it.
- **An `IAcpPermissionApprover` hands an ACP agent's permission request to the host, so an application that lets a person decide a
  tool call can.** The door rejected every request of a read-only turn and allowed each of a write turn once, so nothing was left to
  decide. Registered through `AddAcpAgentSession(permissionApprover:)` (and `AcpAgentSession`'s constructor), it is asked each
  `session/request_permission` of a write turn with the agent's tool call and its options, and answers `Approve` (the `allow_once`
  option), `Deny` (`reject_once`, else `reject_always`, else `cancelled`) or `Choose(optionId)`. The response is written once: with the answer,
  as `cancelled` when the turn is cancelled, or as a refusal when half of the turn's inactivity window has passed unanswered, and an approver
  that throws, answers null or names an option not offered refuses. A read-only turn never asks it. The new ability `permission-requests`
  (`AgentAbilities.PermissionRequests`, in `All`) is `Supported` on a door registered with one and `Unsupported` on every other door. With none
  registered the door behaves exactly as before. Proved against SOURCE-DERIVED `session/request_permission` frames through the stand-in agent
  (answered allow, answered deny, a named option, never answered, cancelled), not against a real agent.
- **`IAcpExtensionReader` teaches the ACP door a third agent's extensions, and a door reads exactly the set its registration names.**
  The door read the two shipped agents' `_meta`, error `data` and limit frames inline for every agent, so an agent with keys of its
  own could not be read without a fork. A reader answers three things, each defaulting to nothing: an update (`AcpUpdateReading`: events
  to yield, and a failure held until the turn fails; the same reader's next reading replaces it, a reading with none clears it), an error
  (an `AgentFailure`) and a prompt's answer (`AcpStatedFailure`: a failure stated on a turn the agent ended normally). The shipped reads are
  `AcpExtensionReaders.Claude`, `.Codex` and `.AirSessionFailure`, and `.Default` is all three, which is what `AddAcpAgentSession` and
  `AcpAgentSession` read when `extensions` is null, so nothing changes for a host that names none; naming a set narrows a door to it, and
  an empty one reads none of them. The door keeps the protocol's own reads (the sign-in code, the stop reasons, the model option); a reader's
  `SessionStarted` or `SessionEnded` is dropped, and a JSON shape fault in a reader loses only its reading. Proved with an invented agent
  whose keys no shipped reader knows, not with a real one.
- **An `AgentAccount` can be a key, and a provider declares the variables it reads.** An agent run on an API key or through a
  gateway could not vary per turn, because an account was a name and a home, and a host that wanted an agent not to inherit another
  provider's key had no list to strip from. `AgentAccount.Home` is now optional and `AgentAccount.Environment` carries entries the
  host supplies for the turn; `AgentAccountMapping.Variables` names what the provider reads (the home variable first), and an entry
  outside it, the home variable as an entry, or a value holding a control character refuses the turn as `account-invalid` before a
  spawn. The claude door declares `ANTHROPIC_API_KEY`, `ANTHROPIC_AUTH_TOKEN`, `CLAUDE_CODE_OAUTH_TOKEN` and `ANTHROPIC_BASE_URL`, the
  codex door `OPENAI_API_KEY` and `CODEX_API_KEY`, from the programs' documentation and not a measurement; `AddAcpAgentSession` takes
  `accountVariables`. A value reaches the child's environment and nothing else (D20): never argv, a log line, a diagnostic, an event,
  `AgentAccount.ToString()` (it lists the names) or the pool's store, which files an account by provider and name. A usage read of a key
  account is `account-refused`. `docs/guide.md` says how to strip another provider's variables.
- **The Claude CLI door keeps a subagent's lines apart from the session's, and `ToolCall` and `ToolResult` carry `ParentCallId`.** A
  subagent's lines reach the session's stdout with `parent_tool_use_id` set to the call that spawned it, and the reader never read the
  field: a subagent's `TodoWrite` replaced the session's plan, its usage ticked as the turn's, and its last text or error field could
  become the turn's fallback text or failure. A line carrying the field now yields its calls and results with `ParentCallId` set to
  the spawning call (null for the session's own) and moves nothing the session owns: no `PlanUpdated`, `UsageLive`, fallback text,
  failure reading, reported model or text delta. A line without the field reads as before. Seen with an asynchronous, un-nested,
  successful subagent only; a synchronous, a nested and a failed one were not.
- **The ACP door carries `AgentSessionOptions.Model`, or ends the turn before the prompt, and `AgentAbilities.Model` says which a door
  does.** The door read no model option, so a turn that named a model on an ACP agent ran on the agent's own default and said nothing.
  It now finds the model option the agent states in its `session/new` answer (by its `category`, never its id) and sets the model with
  `session/set_config_option` before `session/prompt`. The agent's answer decides: an error, or an answer that puts another value of
  its own list in the model's place, ends the turn as `Unsupported` with subtype `option-unsupported`, `AgentFailureKind.Fatal` and
  `NeverSent`, and the diagnostic names the agent's words and the models it offers; an agent that states no model option ends it the
  same way. An id the list does not name is the agent's to accept (`claude-agent-acp` takes a full id and answers its alias), so the
  list never judges it. No `SessionStarted` precedes a refused turn. The new `model` ability is `Supported` on both CLI doors and
  `Unknown`, `Negotiated` on the ACP door, so a door that states it `Unsupported` is refused before anything is spawned, as for any option.
  **A host's own provider adds a claim for it** (`AgentAbilities.All` gains a member).
- **A model an agent will not run is a hold the pool keeps against that account and model.** A `model_not_found` read `Fatal` with no
  restriction, and the pool holds a fatal failure only when it carries one, so it picked the same account and model again. The failure
  is now `Fatal` with a restriction whose `Subject` is `Model`, `Cause` `Unknown` and `Recovery` `OwnerAction`, so the pool skips that
  seat, serves another model on the same account, and frees it only when the host calls `ClearAsync`: no enum member and no duration
  was added. It is read from the claude CLI's `model_not_found` category (before the bare 404 beside it) and its own sentence ("There's
  an issue with the selected model…"), from `claude-agent-acp`'s `errorKind` of the same name, and from each refusal the ACP door makes
  for `AgentSessionOptions.Model`. The codex CLI door states no field and no sentence for it was recorded, so its refusal is still a
  plain `Fatal`. Where one door's field read equally severe but one carried a restriction and the other none, the one that carries it
  now decides.
- **A read-only view of another task's memory: `IViewableMemory.ViewOf`, `IMemoryView`, `MemoryViewItem`, `IMemoryViewCheck`**
  (**D242**). A second host reads the facts another host owns and writes, without copying them. `IMemoryView` has no write path in its
  type; a recall, an expansion or `RevisionOfAsync` through it reinforces nothing, co-activates nothing and ages nothing, and a reference
  outside its task reads as a missing one. Each result names its source task, the owner's reference, its opaque revision, its relations and
  its `MemoryStanding`, so an owner's supersession or end is read at the next call. A host's `IMemoryViewCheck` is asked about a
  reference before an expansion reads anything. `CompositeMemoryEngine.Views` (and `MemoryEngineBuilder.UseView`) recall from a view beside
  the blend's members and route an expansion by `MemoryRef.Engine`; a write naming a view's reference is refused. An engine over a store
  without revisions, or with no graph member, reports `HoldsView` false and `ViewOf` throws.
- **A supersession can apply as one change: `ISupersedingMemory.SupersedeAsync`, `MemorySupersession`** (**D242**). One call stores
  the successor and ends every named predecessor, each guarded by the revision its approver read, in one store transaction — afterwards
  the successor is current and every predecessor ended by it, or nothing changed and the result says which predecessors moved, with
  their revisions. It carries the same optional key, so a repeat answers that it applied, naming the successor. A new optional store
  capability, `ISupersedingMemoryGraphStore`, on all four stores; an engine over a store without it refuses and never stores then ends.
  A remember with `MemoryWrite.Supersedes` goes through the same one transaction where the store holds it, with no reason and no
  revision judged, so a refusal or a failure stores nothing and its answers are otherwise those of storing then ending (**D411**).
  `MemoryChangeGate`'s store-first path is unchanged.
- **A memory write can carry a caller's key, and a repeat with it answers a receipt instead of writing again: `OperationKey`,
  `IKeyedMemory`, `MemoryReceipt`** (**D242**). A remember, a relation, a confirmation and an end each take an optional opaque key
  scoped to (engine, task); the receipt — call kind, reference, revision after, `Created` or `Refreshed` — commits in the effect's own
  transaction, a repeat moves no revision and adds no weight, the same key with other content throws `MemoryKeyConflictException`,
  and `ReceiptAsync` reads one without effect. A remember's or a supersession's declared `MemoryWrite.Links` are part of what the key
  answers, and a repeat writes only a declared link its entry lacks, so a retry heals one that failed. Receipts expire
  (`GraphMemoryOptions.ReceiptRetention`, thirty days) and a later keyed write purges them. A new optional store capability, `IKeyedMemoryGraphStore`, on all four stores (one migration adds
  `lyntai_memory_receipt` on SQLite and Postgres; the portable line does not carry receipts); an engine over a store without it refuses a
  keyed call. Un-keyed calls are unchanged.
- **A stored fact can be re-checked by its host, and a failed check ends it: `MemoryWrite.Recheck`, `IConfirmableMemory`**
  (**D240**, **D241**). The re-check is opaque text the library never reads or runs. `DueAsync` lists the live entries last confirmed before an
  instant or never; `ConfirmAsync` records `Held` (a forward-only stamp) or `Failed` (the host confirmed the claim no longer holds: the
  entry ends at the confirmation with the host's note), optionally bound to the revision read. Two nullable columns in one migration on
  SQLite and Postgres (`recheck`, `confirmed_at`), and the text and the stamp on the portable line.
- **An agent can write and end what it remembers through tools the host registers: `AddMemoryWriteTools`** (**D239**, **D241**).
  `<engine>_remember` and `<engine>_end`; `AddMemoryTools` is unchanged, so no existing agent gains a write. The host owns the
  task, the grade (always associative), the scope and a metadata stamp (`MemoryWriteToolOptions`). A write returns `mayUpdate`;
  `disputes` and `amends` apply alone; `supersedes` and the end tool go through the approver, bound to the revision read. A remember
  that lands on a held entry keeps its grade (`MemoryWrite.KeepStoredGrade`), the tool states no `validFrom` or `validTo` unless
  `MemoryWriteToolOptions.ModelMayStateValidity` (a call passing one is refused, naming the end tool), and the end tool refuses an `at`
  after now by `MemoryWriteToolOptions.Clock` (**D361**, **D363**). Its metadata stamp lands on a new entry only, so a restatement
  keeps the host's bag (`MemoryWrite.KeepStoredMetadata`, **D372**), and a `validFrom`, `validTo` or `at` that is not a string, is blank
  or does not parse is refused with an error naming the field, never read as absent (**D373**). An ended entry stays ended: a refresh keeps its bounds, and a
  supersession whose successor has ended applies nothing, refusing every predecessor (**D362**).
- **A proposed supersession or end can be put to an approver: `IMemoryChangeApprover`, `AddMemoryChangeApprover` and
  `MemoryChangeGate`** (**D241**). Each proposal names the exact references, the claim, the evidence and the revision read; with no
  approver registered nothing ends, an approver that throws or answers nothing refuses, and an approval applies only to that
  revision (otherwise `Changed`). The library ships no approver that approves by itself. `MemoryChangeRequest` carries the
  `Successor`, the `At` and the successor's `Write`, everything that applies, and the gate refuses an instant before a target began, or
  a successor that has ended, before any approver is asked (**D363**). The file store writes a keyed end's or confirmation's memory
  file, then one journal line holding the effect and its receipt, so a receipt never answers for an effect the entry lacks; a crash
  between the two leaves the effect with no receipt, and a retry that names the revision it read is then told `Changed`. Receipts
  expire by the calling engine's clock on every store (**D407**, **D366**). A view's `IMemoryViewCheck` gates the reference named, not what an expansion returns (**D365**).
- **Two live entries that may disagree can be marked by their writer: `MemoryWrite.Disputes` and `MemoryWrite.Amends`, or
  `IRelatableMemory.RelateAsync`** (**D240**, **D241**). Neither ends anything. A recall reports `MemoryItem.Relations` where the
  other end is in the same reading, as the writer's attributed assertion; the memory tools and a rendered memory say so in fixed
  words. The optional `ITypedLinkMemoryGraphStore` reads typed links among a set of entries on all four shipped stores.
- **A write can be shown the live entries it may update: `IMemoryCandidates.FindUpdatesAsync`** (**D239**). The graph engine and the
  blend list the entries of the write's own task and scope that are valid now, each with its basis (lexical, or similarity
  where an embedder is wired) and its revision, and apply none (a blend asks every member a superseding write could reach and
  interleaves their candidates rank by rank); nothing is reinforced, linked or written. The default limit is ten: measured on 70 revised-fact pairs among a LongMemEval haystack, the lexical basis puts the true predecessor in the first four for 54% and in the first ten for 89%.
- **An entry can be ended by reference, with a reason: `IEndableMemory.EndAsync`** (**D239**, **D241**). The graph engine and
  the blend end an entry through the optional `IEndableMemoryGraphStore` (all four shipped stores), which keeps it whole
  under `History` as `MemoryValidity.EndedReason`, takes it out of `Current` and is never undone by a recall. An end may
  carry the `MemoryItem.Revision` it was reviewed on and applies only if that is still current, otherwise returning
  `MemoryEndOutcome.Changed` and writing nothing. A re-remember moves the revision only when it changes the headline, grade,
  metadata, valid time or re-check, on every store (**D409**), so a review read before an identical one still applies. Two nullable columns in one migration on SQLite and Postgres (`ended_reason`,
  `revision`), and `endedReason` on the portable line, where an import refuses one that comes without the end it explains.
- **An example image pipeline: `samples/Lyntai.ImagePipeline`** (**D230**). It drives `ComfyUiProvider` through five
  API-format workflow templates (setup image, variation, compose from style, subject and pose references, inpaint, upscale),
  each mapped by a manifest to the provider's option keys. Every step writes a recipe (template and its hash, fields, seed,
  models, inputs and the output's pixel hash), and a replay compares decoded pixels. No library type or option changed;
  `docs/generation.md` §12 has the model layout, the node packs, the role mapping and the recipe format.
- **A generation request names a checkpoint, LoRAs and sampling parameters, and each backend declares which it honours**
  (**D231**). `MediaRequest` gains `Checkpoint`, `Loras` (`MediaLora`: a name and a weight), `NegativePrompt`, `Seed`,
  `Steps`, `CfgScale`, `Sampler` and `Scheduler`, and a durable job carries them. `ProviderCapabilities` gains
  `Parameters` (names in `MediaParameters`; empty honours none) and `Unhonourable(request)`. The router skips a backend
  that does not declare a parameter a request names, and every backend refuses one it does not declare before any
  call (`Unsupported`, through `ParameterRefusal`): the three local ones, and `OpenAiImageProvider`, `FalProvider` and
  `PiperProvider`, which declare none. A checkpoint is never silently ignored. Size stays the advisory
  `Options["size"]`. New options: `LocalDiffusionOptions.CheckpointDirectory` and `LoraDirectory` (each declared only when
  set), `Automatic1111Options.HonouredParameters` (defaulting to what stable-diffusion.cpp's `sd-server` honours) and
  `LoraRequestField` (its `lora` payload field, listed from the server before a render), and ComfyUI's `*-path`
  option keys, which name the graph field for each parameter, each LoRA and the size hint.
- **`FalOptions.RequestPaths` sets the path a sub-path fal model is polled, fetched and cancelled under** (**D232**).
  Keyed by the model id as submitted; a model not listed keeps the owner-and-app default, and the submit goes to the
  model's own path either way. A host whose model fal addresses differently corrects it in configuration.
- **`FalOptions.JsonFields` names the `Options` keys fal receives as raw JSON** (**D232**), for a field that is an object
  or an array, such as a custom `image_size`. Every other option is still a string, and the type of
  `MediaRequest.Options` is unchanged. A listed key whose value is not valid JSON is refused as `Unsupported` before
  any call, naming the key.
- **A failed agent turn says what failed** (**D219**). `SessionEnded.Failure` is an `AgentFailure` on every failed
  turn of both CLI agent sessions, null on a good one: a `Kind` (`Limit`, `Access`, `Transient` or `Fatal`), an
  optional `Restriction` (what ran out, what it holds back and how it ends: a reset moment, a retry-not-before, an
  owner action, or unknown) and a `Delivery` (`NeverSent`, `Taken` or `Uncertain`), which is what a retry has to
  know. The kinds map onto the existing verdicts and add none. A recovery is stated only where the door says so,
  never invented, and what an agent said or a tool printed never classifies the turn.
- **A description of what an agent can do, and a registry to ask it** (**D219**). `AgentProviderDescriptor` states
  an agent's doors and, per door, a claim for every ability (`Supported`, `Unsupported` or `Unknown`, with a
  source and its evidence), so an ability nobody measured is unknown rather than guessed. `IAgentProvider` is a DI
  collection beside the keyed sessions, resolved by id through `AgentProviderRegistry`, and an unknown id throws
  naming those that exist. Both CLI agent registrations also register their provider. `AddAgentProvider` adds
  another agent, and an option a door states unsupported is refused before anything is spawned.
- **A bounded retry for an agent turn that failed transiently, off unless you ask** (**D219**, **D348**, **D349**).
  `AddAgentRetry(o => …)` wraps every registered `IAgentSession` in a `RetryingAgentSession`. It retries only a
  `Transient` failure, within `MaxRetries` (2), waiting on the `TimeProvider` in the container (the system clock by
  default) from `InitialDelay` (2 s) doubling to `MaxDelay` (30 s), with no jitter, and stopping at a cancellation. A turn whose prompt was never sent is sent again; one the door had
  taken resumes its conversation with a continue word (`ContinueWord`, "continue"), marked `AgentSessionOptions.ContinuesTurn` so the
  Codex exec and protocol doors do not send again the system prompt the conversation already holds (the Claude door's
  `--append-system-prompt`, which lasts one process, still carries it); one that may have run a tool step, or has no session to
  resume, is not retried and its terminal says so. A limit, an access failure or a fatal one is never retried. Wrapping keeps who
  disposes a session: one registered by factory or type is disposed with the provider or scope that built it, and a registered
  instance stays the host's.
- **An agent session's event stream carries a plan and a usage reading that can say "unknown"** (**D219**).
  `PlanUpdated` is the agent's whole plan as it now stands (claude's `TodoWrite` list, codex's `todo_list`);
  `UsageReading` holds nullable counts, a unit, a scope (`Turn` or `Cumulative`) and the time the library read
  it, so a count a door never sends is `null` rather than the 0 that `UsageFinal` has to show. `UsageLive` and
  `UsageFinal` are unchanged, and `SessionEnded` now says it ends the TURN, the conversation being the resume
  token. A codex `todo_list` is now a plan and no longer surfaces as a tool step.
- **An agent turn can run under a named account** (**D219**). `AgentSessionOptions.Account` is an `AgentAccount`
  (`Provider`, `Name`, `Home`); each CLI door sets its own configuration-home variable (`CLAUDE_CONFIG_DIR`,
  `CODEX_HOME`) to `Home` for that turn only, and states the new `accounts` ability with an `AgentAccountMapping` on
  `AgentProviderDescriptor.Accounts`. Lyntai creates no profile, signs in to none and stores no credential. An
  account of another provider, a blank name or home, or a door that states `accounts` unsupported is refused before
  anything is spawned, with the subtype `account-other-provider` or `account-invalid`. The other-provider check is
  `AgentProvider`'s, so resolve the provider when the account may be the wrong one; a host's own `IAgentProvider`
  that does not state `accounts` reads `Unknown` and the account reaches its door. `Home` should exist and be
  absolute: claude creates a missing home signed out and `codex-acp` exits at startup.
- **An account pool with a restriction reducer, off unless you register it** (**D227**). `AddAgentAccountPool`
  registers an `AgentAccountPool` that walks ordered `AgentChoice`s account by account, is asked once per turn
  (`PickAsync`) and told how the turn ended (`ReportAsync`). A failure holds its own restriction; holds are
  independent and every covering one must permit; a stated reset or a `ClearAsync(id, revision)` lets one leased
  attempt through, and only its success lifts the hold. An unstated recovery stays held until the host clears it
  (`UnknownProbeAfter` is the host's option), and a shared allowance is held only where an `IAgentAllowanceSource`
  supplies one. `IAgentAccountPolicy` picks among permitted seats. State is kept through the key-value store, and
  two processes sharing one pool are out of scope.
- **One account can serve every door of an agent** (**D234**). A CLI and an ACP adapter stay two providers, and each
  names the agent it shares accounts with: `agent:` on `AddClaudeCliAgentSession`, `AddCodexCliAgentSession` and
  `AddAcpAgentSession`, or `AgentProviderDescriptor.Agent` (its `AccountKey` is that, else its id) on a provider of
  your own. An `AgentAccount.Provider` is that key, each door accepts it, and the pool holds one account once, so a limit,
  a cool-off or a clear through one door is the other's. Doors of one agent must read the home through the same variable:
  `AgentProviderRegistry` refuses a set that does not, and so does `AddAgentProvider(descriptor, factory)`, a new overload,
  at the call. `AgentAccountPool`'s constructor takes the providers' descriptors last, and an account whose key is neither
  its choice's provider nor that provider's agent now throws when the pool is built rather than at `AddAgentAccountPool`.
  A hold already stored for an account filed under a provider id keeps its key.
- **A transcript, a bounded brief and a hand-over decision** (**D228**). `RecordingAgentSession` folds any
  `IAgentSession`'s events into an `AgentTranscript` (`AgentTranscriptRecorder`); `AgentBriefComposer.Brief` makes a
  brief from it with no model: the host's words verbatim and first, the agents' output quoted as their claim, each
  turn's last message, the last plan, host facts and a count of what was left out, within `MaxCharacters` (6000, set
  by `AddAgentBrief`) counted in characters and cut in a stated order. `AgentHandover.Decide` resumes only for the
  same provider, door and account with `resume` stated supported, and otherwise says why it starts fresh.
- **An agent that speaks the Agent Client Protocol** (**D225**, **D226**). `AddAcpAgentSession(id, command, …)`
  registers it as its own keyed `IAgentSession` and `IAgentProvider`, one door `acp`: `initialize`, `session/new`,
  `session/prompt`, `session/resume` or `session/load` by what the agent states, and `session/cancel` on a cancel. Its
  updates map onto the event stream, its permission requests are answered by the access mode, and its errors and
  typed failures read into `SessionEnded.Failure`. It needs a runner that implements the new
  `IProcessRunner.ExchangeLinesAsync`, a live stdin; the shipped `ProcessRunner` does, and a host's own runner that
  does not reads as unsupported.
- **An optional reading of an account's allowance through the vendor's own server** (**D222**). `IAgentUsageSource`
  returns an `AgentAllowanceReading` (windows with their use, length and reset, a plan, a time and `HasRoom`) or an
  unknown with a reason; both CLI doors' providers are the source. It is off unless `AddAgentUsageReading` is called,
  nothing in the library calls it, and it runs the vendor binary under the account home only for a version whose
  response was validated (claude 2.1.296, codex-cli 0.160.0). The door's `usage-reading` claim declares its side
  effects with `AgentSideEffects`.
- **Explicit valid time and supersession for graph memory** (**D215**): `MemoryWrite.ValidFrom`, `ValidTo`
  and `Supersedes` preserve earlier evidence while current, as-of and history readings select the stated
  interval. All four shipped graph stores support it; unsupported engines refuse timed writes. Additive SQL
  migrations retain existing data as untimed, and graph export/import preserves validity with version 2 lines.
- **Tested Microsoft.Extensions.AI integration recipes in both directions** (**D216**):
  `docs/extensions-ai.md` composes through the existing bridge and text client without a new adapter package.
- **`llms.txt` and `context7.json`, for coding agents** (**D197**): an index of the docs written for language
  models, and the configuration the Context7 documentation index reads — both carrying README's agent rules.
- **The guide says when to use Lyntai and when not to, and starts from three scenarios.** It places the library
  against Microsoft Agent Framework, LiteLLM and memory services such as Mem0 and Zep, naming where each is the
  better choice. Then come three minimal programs, compiled against the library: routed text with a fallback
  and a hard token cap, long-term memory for an assistant, and tool calling with approval. README links to
  both.
- **`UseVectorSpace(id)`: vectors from two embedders are never mixed or compared** (**D199**). A store compares
  vectors by dimension alone, so a new model of the same dimension silently scored against the old one's vectors.
  With a space declared, each collection is stamped with the space that wrote it; a write into another space's
  collection throws, a search of one finds nothing and warns, and a graph engine's `ReindexAsync` moves a
  collection to the declared space. Undeclared, nothing changes.
- **`ClaudeCompletionOptions.Tools`: a consumer's one-shot claude calls get ONLY the built-in tools listed** (**D190**).
  `[]` leaves none, so `CompletionByConsumer["default"] = new() { Tools = [] }` beside
  `McpToolHostOptions.ToolsByConsumer["default"] = []` keeps every tool from a `memory` or `scoring` call that reads
  stored content. `DisallowedTools` denies by name, so it passes a tool a later CLI adds. Unset, nothing changes.
- **A recall can explain itself: `MemoryQuery.Explain` attaches `MemoryRecall.Candidates`** (**D200**). Each
  candidate a graph engine considered comes back with the seed channels that found it and its rank in each, its
  hop, its score, the verifier's verdict, its position and its `MemoryCandidateOutcome` — returned, floored, cut by
  the limit, filtered by the verifier or cut by the budget — so an entry that was never a candidate is told apart
  from one ranked off the page. A blend carries its members' lists and re-reports its own cut. Off by default, and
  the recall it explains is unchanged.
- **A composition reports what it left out: `MemoryComposition.RenderWithManifest`** (**D201**). It returns
  `Render`'s text byte for byte beside one entry per item — the section it went to, whether it was rendered, cut
  by the budget or dropped as a duplicate line, and the characters its line costs — so recalled material the
  budget dropped is no longer a silent absence. `Render` itself is unchanged.
- **The memory wiring check is data a host can read: resolve `MemoryWiringReport`** (**D202**). Each finding
  carries its `MemoryWiringProblem`, the engine it is about and the sentence that was only ever logged, so a host
  can surface a seam that is registered and never runs without a log or `StrictWiring()`. The Warning log and the
  strict startup failure are unchanged.
- **A graph store can report its size: `ICountableMemoryGraphStore.CountAsync`, and
  `GraphMemoryEngine.CountAsync` on top** (**D202**). Entries, authoritative entries, links and distinct subjects
  per engine, task and scope; the engine adds how many entries are buried below its retrievability floor, which
  only it can judge. All four shipped stores implement it; a store of your own that does not makes the engine
  answer `null`, never zero.
- **A curated entry carries a `Revision`, and an update can refuse a stale one** (**D203**). Two writers editing
  one entry used to lose an update silently. `CuratedMemory.Revision` is 1 when added and advances on every
  write, and `IRevisionedCuratedMemoryStore.UpdateAsync(id, expectedRevision, …)` writes only while the entry is
  still at that revision, returning `CuratedUpdateOutcome.Updated`, `NotFound`, `Stale` or `Refused`. Of two
  writers holding one revision, exactly one wins. All four shipped stores implement it. One additive migration
  (`M202610241721_CuratedRevision`, SQLite and Postgres) gives every existing entry revision 1. A store of your
  own needs no change and reports revision 0.
- **Curated memory can be exported and imported as JSONL: `IPortableMemory`** (**D204**). `ExportAsync(taskKey,
  scope, writer)` writes one versioned line per entry — kind, content, enabled, metadata, grade, timestamps and
  revision — for one named task, with no whole-store form; `ImportAsync(taskKey, scope, reader)` writes them under
  the task and scope it names and nowhere else, leaves an entry the target already holds untouched, so a second
  import adds nothing, and refuses a malformed or newer-version file before writing anything. A blend exports its
  capable members and names the rest. No vectors travel, and an import cannot know what the target forgot: a file
  taken before a forget brings that content back. `CuratedMemoryEngine` implements it, and the graph engine too
  (below).
- **A request can refuse to have its JSON schema or tools degraded: `TextRequest.RequireNativeSupport`**
  (**D205**). A fallback from an HTTP backend to a CLI used to turn the schema into prompt text, a local GGUF
  model dropped it, and tools a backend cannot call only warned. With the flag set, the router skips a candidate
  that would degrade either, recording why, and a call no candidate can serve natively answers `Unsupported`
  naming each. `ProviderCapabilities.SupportsStructuredOutput` is the new declaration: true for the HTTP and
  Ollama chat backends, false for the CLIs and LLamaSharp, and as declared for a bridge. The default is
  unchanged, and the response cache keeps such a request's replies apart.
- **A usage budget can be a HARD cap: `BudgetOptions.ReserveCostUsd` / `ReserveTokens`** (**D206**). The soft
  check let every call already in flight overshoot a cap. With a hold set, each call reserves that amount before
  it runs, admitted only if spend plus every in-flight hold still fits, and settles to what it reported
  afterwards, whether it succeeded, failed or was cancelled; a hold whose caller died stops counting after
  `ReservationLifetime` (15 minutes). The text door, the generic router's governance and the inline and
  streaming media doors use it; a media submission keeps the soft check. The optional `IReservingUsageTracker`
  is the capability, implemented by the in-memory, SQLite and Postgres trackers — atomically on both databases,
  so the cap holds across processes. Migration `M202610241822_UsageReservation` adds the
  `lyntai_usage_reservation` table. Unset, nothing changes, and a custom tracker keeps the soft check.
- **One `lyntai.call` span per call, carrying the consumer, with every provider attempt nested under it** (**D207**).
  A fallback used to read as unrelated `chat {model}` spans; now it is one call with two children. Every text front
  door opens it, default and named, completion and stream, outside refusal screening, so it carries the verdict
  the caller got; the generic router opens it for embeds, reranks and an application's own kinds. Tagged
  `lyntai.consumer`, `lyntai.call.operation`, `lyntai.call.door`, and `error.type` when the call failed. It
  carries no `gen_ai.*` tag and records no request or reply text. The attempt spans are unchanged.
- **The response cache can be partitioned by consumer: `CacheOptions.PartitionByConsumer`** (**D208**). The key
  leaves `Consumer` out so one trust domain shares hits, which serves one tenant's reply to another when consumers
  are tenants. With the option set, the front door stores under `ResponseCacheKey.ForConsumer` — the same key
  prefixed with the consumer, matched case-insensitively — so two consumers never share an entry, on every
  backend. `ResponseCacheKey.For` and the default are unchanged, so every existing entry still hits.
- **A graph memory can pin its embedder: `GraphMemoryOptions.VectorProviderId`** (**D209**). A graph engine's
  embeds routed over every vector backend in registration order, so a backend registered for anything else could
  fill its index, and a failover wrote a second model's vectors into the same collection. Pinned, the named
  backend alone embeds the engine's writes, its semantic-seed query (`MemorySeedRequest.VectorProviderId` carries
  the pin to the channel) and its `ReindexAsync`, and a failed embed is not retried on another model. An id naming
  no backend, or one that does not embed, throws when the engine is built; a pin with no vector store is the new
  `MemoryWiringProblem.PinnedVectorProviderWithoutIndex`. Unset, nothing changes.
- **A tool call can be approved before it runs: `IToolApprover`, registered with `AddToolApprover`** (**D210**).
  `ITool` had no approval hook, so a host could not gate a side-effecting tool. Every registered approver sees
  the tool name, the arguments a guard left, the request's consumer and the native call id, and must approve, on
  the tool loop's native and prompt paths and the hosted MCP endpoint alike. A refusal, or an approver that
  throws, is the call's result — `error: tool call refused by approval: <reason>` — and the loop goes on;
  `GatedToolResult.Denied` marks it, and `ToolInvocation.InvokeGatedAsync` has an overload taking the approvers.
  With none registered, nothing changes.
- **An interrupted re-embed resumes where it stopped, under a declared vector space** (**D212**). A graph
  engine's `ReindexAsync` re-embedded the whole task on every run, so a pass interrupted near the end of a large
  task was paid again in full. It now goes in id order and records, in each collection's vector-space stamp, the
  entry through which the collection is done; a rerun into the same space skips those and reports them as
  `MemoryReindexResult.Resumed`. Until its pass finishes a collection is searched and read back by neither space
  and written only by the new one, and it is stamped once none of its entries failed. A rerun into another space,
  or with no space declared, starts over.
- **A graph memory can be exported and imported too, decay state and links included** (**D213**).
  `GraphMemoryEngine` now implements `IPortableMemory`: each entry travels with its stability, difficulty, recall
  count, signals, provenance, grade, metadata and subjects, its ages measured from where its engine stands, and
  each link with its weight. An import lands them under new ids, each age as far behind the target's position as it
  was behind the source's, so a buried entry stays buried and a recall ranks as it did; it ages nothing the target
  already held, leaves an entry the target holds exactly as it is (save that a retry names the successor a cut import left
  unnamed), and counts a link whose other end is not in the file in `MemoryImportResult.LinksDropped`.
  `MemoryExportResult.Links` and `MemoryImportResult.Links` count the links. The store capability is the optional `IPortableMemoryGraphStore`, which all four shipped stores
  implement; over a store of your own without it the engine refuses both verbs and a blend names it in `Skipped`.
  No migration.

### Fixed

- **`ScoringVerificationPolicy` gives no opinion on a recall with a blank query.** Through 3.5.3 it scored the candidates against an
  empty query and its best `EndorseCount` were promoted; the LLM judge already abstained there.
- **A walk expands only entries of its query's task.** Through 3.5.3 a `MemoryWalkOptions.SeedSelector` returning an entry of
  another task had it expanded into the walk.
- **The semantic seed source seeds only entries of the recall's task and scope.** Through 3.5.3 a vector match naming another task's
  entry, such as an orphaned vector, was seeded into the recall.
- **A filtering judge fills the graph recall's page, and `MemoryRecall.Answered` speaks of the returned items.** Through 3.5.3,
  with `VerificationFilters`, the page was filtered after the limit was applied, so under `MemoryVerdictCombination.Fuse` an
  endorsement fused below the page was lost and the page came back short; the filter now applies before the cut under either
  combination, so the page fills with what it keeps, an exact fact beyond the reserve included. `Answered` was `true` whenever the
  judge endorsed anything, including a candidate the page left out.
- **The authoritative reserve takes and returns exact facts in the ranking's order.** Through 3.5.3 it took them in the order they
  were gathered, whatever the ranking policy said; that order decided which made a bounded `GraphMemoryOptions.AuthoritativeReserve`,
  or the default one once exact facts outnumbered the limit, the order they came back in, and which pairs got co-recall edges.
- **A graph prune under a derivable age policy keeps an entry promoted while it ran.** Through 3.5.3 it deleted what its scan had
  judged, so an entry made Authoritative after the scan was removed. Each entry is now judged again and deleted straight after; the
  store's delete is unconditional, so a write landing between one entry's read and its own delete is still lost.
- **A SQLite graph recall keeps the authoritative facts its query matched.** Through 3.5.3, once a scope held as many
  authoritative facts as the candidate limit that the query did not match, every match was dropped from the page, and a
  matching authoritative fact the full-text score ranked below the page reported `Matched = false` and relevance 0. The page
  now orders matched authoritative facts, then unmatched ones, then associative matches, as the other backends do.
- **A failed file graph store write no longer lands in part** (**D402**). Through 3.5.3 an upsert whose memory file could not be
  written aged every entry after a restart, an import that failed part way kept some entries on disk and duplicated them on a
  retry, and a supersession that failed on its second file was ended on disk but open in the process. A write now commits with
  one journal line, after its new files, and a failed commit takes those files back. Not covered: a crash before a refresh's
  commit, or a failed take-back of its file, leaves the refreshed headline, metadata and grade with the entry's state, the totals
  and any receipt as they were.
- **The in-memory and file graph stores keep their own copy of an entry's metadata.** Through 3.5.3 they stored the dictionary a
  write or import passed and returned it on reads, so a caller changing it changed stored memory, and the file store could then
  skip writing a change to disk. Stored metadata is now copied on the way in and read back as a read-only view, so a bag a
  caller wrote or read no longer reaches stored memory, as on the SQL stores, which read back a fresh copy.
- **A graph write whose advance is `NaN` or infinite no longer breaks every age** (**D403**). Through 3.5.3 one such write left
  every age non-finite for good on the in-memory, file and Postgres stores and failed on SQLite; it now moves the position by
  nothing. The in-memory and file stores also drop a non-finite signal from the bag they store, as the SQL stores already did.
- **A graph link or difficulty that is `NaN` or infinite reads as none** (**D408**). Through 3.5.3 such an edge weight or difficulty,
  on a link, a recall's write-back (its review rows included) or a touch, was stored on the in-memory, file and Postgres stores,
  where one `NaN` weight made every strength over the edge `NaN`; SQLite stored an infinite one and refused a `NaN`. A weight is now
  read as 1 and a difficulty as the neutral 5, what a write stating neither gets, and an import reads both the same way. A
  non-finite stability is still stored as given, and a `NaN` one still fails the write on SQLite. A value the SQL stores already
  hold is read as stored.
- **Disposing the container releases the SQLite file `UseSqliteStorage` opened.** Through 3.5.3 the driver's connection pool kept the
  database (and its `-wal` and `-shm` files) open after the service provider was disposed, and a migration left its connections pooled
  too, so the file could not be deleted or moved until the process cleared every pool. The pool for that one file is now cleared when
  the container is disposed and after every `MigrationRunnerService.MigrateUp`; a factory the app supplies is left to the app.
- **A ComfyUI render lost to a server restart no longer polls for ever** (**D369**). An empty history is read against `/queue`
  (`ComfyUiOptions.QueuePath`), and a run in neither is `Failed`, naming the operation; an unanswered queue read still polls.
- **ComfyUI's cancel no longer interrupts another caller's run** (**D370**). It deletes its own pending id from the queue, interrupts
  only when its own id is running (sending `prompt_id`), and otherwise sends nothing.
- **A queued render is billed once** (**D371**) when `generate_fetch` is called twice or a reclaimed job fetches it again, on a tracker
  that records once per key; any other tracker still records every fetch.
- **Postgres stores and matches a curated metadata value past about 2.7 KB** (**D360**), which the other backends always took.
  `M202611151010_CuratedMetaPrefixIndex` indexes `(key, left(value, 256))`, and a metadata match still compares the whole value. A key
  that long is still refused.
- **A failed credential temp file write no longer leaves the file behind.** `OwnerOnlyTempFile.Write` deletes the partial file and
  rethrows when the write itself fails (a full disk), where the path never reached the caller and nothing could remove it.
- **An emoji inside a CJK query is no longer cut in half, a NaN salience no longer erases a real one, a tiny rate limit no longer throws,
  and one failed resolution no longer turns call tracing off.** The search terms of a spaceless run slide over code points, so a
  store is never handed a lone surrogate. `MaximalSalienceCompositionPolicy` skips a non-finite value another policy reported. A
  per-consumer or global rate that is NaN or too small to make a wait refuses the call (`MaxWait` is the bound) where it threw
  after taking a permit. `AddTextCallTracing` resolves its sinks again on the next call after a failed first resolution.
- **A one-shot `claude` call no longer takes a subagent's words as its answer, and a hand-over brief no longer throws on a lone surrogate.**
  A line naming a parent tool call is read as that subagent's, not the turn's. A tool name or message holding an unpaired high
  surrogate threw `IndexOutOfRangeException` out of `AgentBriefComposer.Brief`. Two smaller ones: a `codex login status` text that
  negates "logged in" in a sentence reads as unknown (not authenticated) rather than signed in, and a Claude reset stamp with no
  offset is read as UTC where it was read in the host's zone. A usage reading is stamped by the clock the container registers.
- **`LlamaSharpProvider` frees its weights when the executor fails to build, and `Dispose` waits for a generation in flight.** A throw
  building the executor left the weights on the field for the next call to load a second copy over; `Dispose` freed the model under a
  running generation. A call made after `Dispose` now answers `Failed` where it threw `ObjectDisposedException`.
- **A refused fal submit is classified by its status.** `FalProvider` left the verdict of a refused submit to the
  words of the answer; a `403` or `401` is now an auth failure and a `429` is rate-limited, so the router benches the
  account instead of asking it again. fal's first answer to a submit on an account with no balance was
  `403 {"detail":"User is locked. Reason: Exhausted balance. …"}`.
- **A fal model with a sub-path is polled under its owner and app.** `FalProvider` polled, fetched and cancelled a
  model such as `fal-ai/flux/schnell` under its full path, which fal's documentation says answers `405`, and a `405`
  polls as still running, so such a render would never have been seen to finish. It now submits to the full path and
  polls, fetches and cancels under `fal-ai/flux`, as fal documents; a finished render of `fal-ai/flux/schnell` has since
  confirmed it, and the full path answered `405` (`docs/generation.md` §3).
- **A bridged provider enforces its provider timeout.** `AddBridgeProvider` bounds a completion as a whole
  and a stream by inactivity, returning `Timeout` so routing can advance. Previously a hung delegate could
  hold the call until the caller cancelled.
- **A forget from another process no longer leaves a racing write's vector behind** (**D198**). Through 3.5.3 a
  graph engine serialized a forget against writes and re-embeds on the same instance only, so a second process
  over the same store could index a vector for an entry the forget had just deleted, leaving its content
  readable in the similarity index. A forget now sweeps the index again after deleting the nodes, and every
  vector upsert re-reads its entry and takes the vector back if it is gone. Each indexed write pays one more
  entry read.
- **Concurrent opens of the SQLite stores could share one connection.** Two callers renting from the driver's
  connection pool at once could be handed the same handle, which surfaced as an intermittent `cannot start a
  transaction within a transaction` or a disposed handle. The factory now serializes the rent. A connection a
  consumer opens itself on the same connection string is not covered.

## 3.5.3 — 2026-09-30

### Fixed

- **A hosted one-shot claude call keeps its consumer's settings file** (**D190**). The CLI applies only the LAST
  `--settings`, the earlier file dropped whole, and a call a tool host serves was handed two: the consumer's
  `ClaudeCompletionOptions.SettingsPath` and then the host's allow-list — so every setting the file carried
  (`disableSkillShellExecution`, a blanked `apiKeyHelper`) was silently lost, a missing file included. The call is now
  handed ONE: the consumer's file merged into the host's per-call file, objects key by key, lists joined, the
  consumer's value winning a clash. A file that cannot be merged — missing, not one JSON object, a relative path — is
  handed after the host's, unchanged, so the CLI treats it as it would with no host: a missing one fails the call
  before any turn.

## 3.5.2 — 2026-09-30

### Added

- **A process runner answers the availability probe itself** (`IProcessRunner.CommandExists`, **D22**). A
  CLI provider's `IsAvailable` now asks the runner rather than checking for the shipped `ProcessRunner` by type,
  so a host's own decorator over `ProcessRunner` that forwards the member keeps a missing CLI skipped by the
  router, where it used to become a failed call on every turn. A runner that does not answer stays optimistic,
  exactly as every BYO runner was.
- **A one-shot claude call's disallowed tools are chosen per consumer** (**D190**):
  `ClaudeCliBackend.CompletionByConsumer` maps a consumer to a `ClaudeCompletionOptions` — its own entry, then
  `"default"`, then the plain argv — whose `DisallowedTools` are denied beside `AskUserQuestion`, which stays
  denied. Handed over as `new ClaudeCliBackend { CompletionByConsumer = … }` through new `AddClaudeCliProvider` and
  `ClaudeCliProvider` overloads, so a scorer or a memory judge can run with no shell where only the agent path
  could deny tools before. With no entry the argv is byte-identical.
- **`--setting-sources` and `--strict-mcp-config` on both claude paths**: `SettingSources` and `StrictMcpConfig` on
  `ClaudeAgentOptions` and on `ClaudeCompletionOptions`, so a run or a consumer's one-shot calls choose which of the
  CLI's user, project and local sources load — an empty list loads none, and no project `CLAUDE.md` then, not even
  one in a parent directory — and start no MCP server from a project `.mcp.json`. Unset, the argv is unchanged. An
  entry the CLI would misread — empty, flag-shaped, holding a comma or whitespace — throws `ArgumentException` when
  set; an unknown source NAME is the CLI's to refuse, which it does before any turn.
- **A one-shot claude call takes a settings file per consumer**: `ClaudeCompletionOptions.SettingsPath` emits
  `--settings`, as `ClaudeAgentOptions.SettingsPath` does for an agent run, so settings a host needs on every call —
  `disableSkillShellExecution`, a blanked `apiKeyHelper` — reach its scorer, memory-judge and utility calls too. A
  command-line settings file outranks the project and local scopes. Unset, the argv is unchanged.

### Changed

- **A null value in a spawn's `environment` REMOVES a variable the host process holds** (**D22**), so a host can
  keep an inherited API key or endpoint out of one CLI it spawns without stripping its whole process. The values
  are now annotated `string?` on `IProcessRunner`, `CliProviderEngine`, both CLI providers and agent sessions and
  their four `Add*` registrations. An empty string still sets the variable empty, which a CLI may read as present.
  <br>**Not a signature change** (nullability annotations only), so nothing rebinds. **What to DO:** a caller
  passing a `Dictionary<string, string>` sees **CS8620** until it types the values `string?`, and a BYO
  `IProcessRunner` declaring `string` values sees **CS8614** until it annotates them; a runner copying the entries
  into `ProcessStartInfo.Environment` already removes a null one.
- **A CLI completion no longer runs in the shared temp directory** (**D196**).
  `CliProviderEngine.NeutralWorkingDirectory` is a directory this process owns under temp, with an unguessable name,
  created before each spawn and removed at exit, so a `.claude/settings.json` any program planted in temp is no longer
  loaded into every library completion and judge call. It scopes SETTINGS only: the claude CLI also reads a
  `CLAUDE.md` from every parent of its cwd, so keep instructions out with a call's `SettingSources` without `project`.

### Fixed

- **An HTTP rerank now reports the tokens its server counted** (**D163**): the `/v1/rerank` transport reads
  `usage.prompt_tokens` into `ScoreResponse.Usage`, counting every segment sent, so a `Budget.PerConsumer["memory"]`
  cap now counts what the scoring verifier spends on an HTTP reranker, and a deployment timing its calls can divide by
  it. A reply without that count leaves `Usage` null, never zero.

## 3.5.1 — 2026-09-26

### Changed

- **A sentence-transformers ONNX export is cut where sentence-transformers cuts it** (**D195**). `OnnxProvider`'s
  window is now also narrowed to `sentence_bert_config.json`'s `max_seq_length`: 256 for all-MiniLM-L6-v2 and 128
  for paraphrase-multilingual-MiniLM-L12-v2, which both ran at 512. A text longer than the new window embeds
  differently from before, in the same vector space; `OnnxProviderOptions.MaxTokens = 512` keeps the old window,
  and `ReindexAsync` re-embeds a graph memory so its stored vectors are cut alike.
- **`IMemoryGraphStore` states that an id is never reissued**, not after a delete, a forget or a restart, and the
  cross-backend contract now pins it on all four shipped stores, which already held it. A `MemoryRef` a caller keeps
  and the engine's similarity index relied on it before it was written down.

### Fixed

- **A forget racing a graph write no longer leaves the write's vector behind.** A write stored its entry and only
  then indexed the vector, with the entry's full content as its payload, so a `ForgetAsync` completing between the
  two left that content readable in the similarity index. The write now indexes under the lock the removal verbs
  hold, after re-reading that its entry survived; one a removal took first reports no `MemorySources.Similarity`.
  Through the same engine instance only, as for a re-embed: a write's index step waits for a running forget or
  prune, and concurrent writes to one engine take that step one at a time.

## 3.5.0 — 2026-09-26

### Breaking

- **`IJobStore` gains `ReportStageAsync` and `ReportStepAsync(JobMessage)`** (**D192**), which carry a job's stage
  and steps as a coded `JobMessage` a reader can localize. They have no default bodies: a default forwarding only
  the text would drop every code without a word. **What to DO:** a job store of your own implements both — the
  text goes where the string members' did, and the records it returns carry the message on
  `JobRecord.StageMessage` to keep its code; the shipped InMemory, SQLite and Postgres stores already do. The runner
  now calls only these two, so logic a store or a decorator keeps in `ReportProgressAsync(string)` or
  `ReportStepAsync(string)` — publishing a progress event, say — moves to them.
- **`WordPieceEncoding` is `TokenEncoding`** (**D191**), with the same three members, because <!-- drift-ok: the entry announcing the rename names the old type -->
  `SentencePieceTokenizer` returns it too. **What to DO:** rename the type where you use it.

### Changed

- **A schedule whose cron or interval changed is re-anchored** rather than fired once more at the slot the old
  trigger computed — a build-time schedule edited between deployments included. A schedule with no recorded
  trigger, which is every schedule on the first tick after upgrading, is recorded and left alone.
- **A graph write embeds before it annotates**, where it annotated first. Both still precede the upsert, and
  neither reads the other, so what is stored is unchanged; an annotator now sees its call after the embed's.

### Added

- **Re-embed a graph memory in place** (**D194**): `IReindexableMemory.ReindexAsync(taskKey, scope?)`, on the graph
  engine and the composite around it, re-embeds a task's entries with the current embedding backend after a model
  change and writes each vector back at its address — ids, links and decay state kept, where the alternative was
  dropping the memory and writing it all again. It writes nothing but vectors, sends `GraphMemoryOptions.ReindexBatchSize`
  (32) entries per embed call, counts a batch whose call failed in `MemoryReindexResult.Failed`, and never writes a
  vector back for an entry a forget or prune removed while it ran through the same engine instance. A blend names
  the members it passed over in `MemoryReindexResult.Skipped` — a semantic member among them, whose vectors stay on
  the old model. Pause writes to the task during the pass; similarity links stay as the old model scored them.
- **A stored vector read back by id** (**D194**): `IReadableVectorStore.GetAsync(collection, ids)` returns each
  present entry once, ordered by id, its vector bit-identical to the one upserted. The in-memory, SQLite and Postgres
  stores implement it; a store of your own may.
- **Filtered nearest-neighbour search** (**D194**): `IVectorStore.SearchAsync(collection, query, k, VectorSearchFilter)`
  narrows a search to the ids in `VectorSearchFilter.Ids` and away from those in `ExcludeIds`, the k boundary applied
  after the filter. A default body serves it for a store of your own; the shipped stores filter in their query.
- **Text providers registered at run time** (**D193**): `UseTextProviderRegistry()` registers
  `ITextProviderRegistry`, whose `Register`, `Unregister` and `SetDefaultCandidates` change the providers and the
  fallback order the default text client routes over without rebuilding the container. The budget, cache, rate
  limit and refusal screening folded onto that client govern them as they do a container provider, cooldown and
  admission are keyed on each one's configuration, and a call already routing finishes on the providers it started
  with. A provider is built at `Register`, through the provider pool, so an id a container provider holds, an id
  that is not the key's slot, or a provider that produces no text is refused there; registering an unchanged
  configuration again builds nothing. A named client (`AddTextClient`) keeps the providers it was composed with.
- **Every front-door call traced and scored** (**D193**): `AddTextCallTracing()` records one `"llm"` step per call
  through `ITraceService` — the consumer, usage, duration, verdict and model, and the reply only with
  `TextCallTracingOptions.RecordText` — then runs the registered scorers `TextCallTracingOptions.Scorers` selects,
  the deterministic ones by default, and saves their results under the trace's session id. Cached and streamed calls
  are traced too, a scorer's own model call never is, and a failure to trace is logged rather than failing the call;
  the reply waits for the step and the scores, so a slow store or an opted-in LLM scorer adds its time to every
  traced call. `TextCallTracing.Into(recorder)` records a run of calls on one recorder of the caller's, each call's
  scores under `{SessionId}#{n}`. It folds at `LyntaiBuilder.TracingDecoratorOrder` (30), outside the response
  cache.
- **Schedules added at run time** (**D192**): `IJobScheduleStore` — list, get, set, remove — holds them, and
  `JobScheduler` lists it on every tick after the build-time schedules, which win a name clash; a store that fails
  is skipped for that tick and warned about once per failure run, and one slower than
  `JobOptions.ScheduleStoreTimeout` (10 s) counts as failed — the build-time schedules are handled before it is
  asked, so it never holds them up. A stored schedule is held to the rules `AddJobSchedule` applies. `KeyValueJobScheduleStore`, registered by
  `AddJobScheduleStore()`, keeps them in the key-value store, one key per schedule; `AddJobScheduleStore<TStore>()`
  registers a store of your own.
- **Job status a reader can localize** (**D192**): `JobMessage` carries a line's `Text` with a `Code` and
  `Arguments`. `JobContext.ReportStageAsync` and `ReportStepAsync(JobMessage)` report one; `JobRecord.StageMessage`,
  `JobContext.StageMessage` and `JobStep.Code`/`Arguments` read it back. The generation job engine reports its
  stages under `GenerationJobMessages` codes, with the same English text.
- **`SentencePieceTokenizer`** (**D191**): SentencePiece Unigram tokenization read from a model's `tokenizer.json`
  — what the XLM-R family of multilingual embedders and rerankers ships — pinned id for id against HF
  `tokenizers` and C++ SentencePiece. It runs the precompiled normalizer and `Replace` rules, `WhitespaceSplit` +
  `Metaspace`, Unigram, and the declared layout of special tokens; any other component is refused at load, by
  name. Special tokens typed in text stay text. Checked against HF on paraphrase-multilingual-MiniLM,
  multilingual-e5, bge-m3, jina-embeddings-v3 and gte-multilingual.
- **`WordPieceTokenizer.Frame`** wraps content ids that are already tokenized in `[CLS]`/`[SEP]`, with no
  truncation — what `Encode` does after cutting to the window, for a caller that windows the ids itself.
- **`MemoryAnnotation.Unanswered` and `MemoryAnnotation.Answered`** (**D175**): an annotator that could not
  judge says so, apart from `MemoryAnnotation.None`, an answer that the fact is about nothing. The graph engine
  records nothing an unanswered annotation carries and leaves `MemorySources.Annotation` off the write, as for
  one that throws. A BYO annotator returning `None` on a failure keeps setting the flag until it returns
  `Unanswered` there instead.
- **`GraphMemoryOptions.SkipAnnotationWithoutVector`** (**D175**): a graph write owed a vector — an embedder and
  a vector store wired, `SimilarityK` above zero — that did not get one skips its annotation, so its `Ran`
  carries neither `Similarity` nor `Annotation` and a rebuild retrying it pays the annotator once. Off by
  default.
- **`ScoreRequest.MaxPiecesPerInput`** (**D177**): a rerank request narrows its registration's
  `InputSegmentation.MaxPiecesPerInput` for that call, and never widens it — for a deployment that sizes each
  call by its measured cost, since one registration's calls vary. Honoured by the HTTP reranker and the ONNX
  cross-encoder wherever they segment; `InputSegmentation.MaxPiecesFor` is the rule. An init property, so the
  record's `Deconstruct` is unchanged.
- **`InputSegmentation.MaxDocumentPiece`** (**D177**): the longest piece a reranker pair's document is cut into,
  in the provider's window unit (characters over HTTP, tokens on ONNX). A piece takes the smaller of it and what
  the window leaves beside the query, so a piece length chosen by measurement no longer moves with the question.
  Null, the default, keeps today's rule; truncating, it is where a document is cut.
- **`LyntaiOptions.ModelOnlyKeyPrefixes`** (**D176**): the key namespaces whose keys overrode a consumer's model
  alone, which live routing never reads — `lyntai.model.` by default. The routing store's warn-once now lists
  each and names every one still holding a key, so a deployment that had pointed 3.2's model-key prefix option
  at a namespace of its own adds it here and learns its overrides went inert, rather than finding them back at
  their defaults. `KeyValueModelRoutingStore.ModelOnlyKeyPrefixes` carries it for a store built by hand.
- **A server refusing `HttpModelOptions.SuppressReasoningFields` is warned of** (**D179**): the first call carrying
  the configured members that is answered with a client error the classifier leaves `Failed` logs one Warning per
  registration, naming the option and quoting the server, buffered or streamed. The memory judge and annotator
  fail open, so a rejected value used to show only as worse recall.

### Fixed

- **An XLM-R or MPNet ONNX export no longer takes a window past its position table.** The window read
  `max_position_embeddings` (514) alone, and those families hold two fewer tokens than they declare; it is now
  narrowed to the tokenizer's declared `model_max_length` (512) where that is smaller, so a long input is cut at
  a length the graph can take. A BERT export's window moves only where its `tokenizer_config.json` declares a
  `model_max_length` below `max_position_embeddings` — where HF truncates too; all-MiniLM-L6-v2 declares both 512.
- **`McpToolHostOptions.ToolsByConsumer` is read as it was checked** (**D190**). The map was validated when the
  provisioner was built but read on every spawn, so a list the caller still held could gain a name the check
  never saw, and a null list threw a bare `NullReferenceException`. It is now copied then; a null list is refused
  with the name check, and both refusals name the consumer key that held the problem.
- **llama.cpp's refusal of an input past its physical batch is `ContextWindowExceeded`.** llama-server answers
  it with HTTP 500 — *"input (5218 tokens) is too large to process. increase the physical batch size"* — which
  classified `Failed`, so a rerank or embedding input too big for the batch counted toward benching a healthy
  host. The classifier now matches "physical batch size", on every domain.
- **`MemorySources.Annotation` is absent when the shipped annotator did not answer.** `LlmMemoryAnnotationPolicy`
  returned `MemoryAnnotation.None` on a refused or non-Ok call, an empty or unparseable reply and its own
  timeout — the value an answer "about nothing" parses to — so a write stored without its subjects was
  reported as annotated, and a rebuild keying on the flag missed every one. It now returns
  `MemoryAnnotation.Unanswered` on each of them.
- **A derived headline, and a judge's content note, are cut near their cap in a spaceless script.** Both cut at
  the last space within `GraphMemoryOptions.HeadlineChars` / `LlmVerificationOptions.ContentChars` wherever it
  fell, so a Chinese note whose one space followed a leading date showed the date alone, and the hard cut
  when there was no space could split a surrogate pair. A space now counts only in the cap's latter half;
  otherwise the cut falls between characters, never inside a pair. Headlines already stored keep their text.

## 3.4.0 — 2026-09-25

### Breaking

- **`AddBridgeProvider` refuses a `Produces` kind other than Text** (**D147**, **D153**). Its delegates answer
  text, so a bridge declaring `ProviderKinds.Vector`, `.Score` or a media kind registered and was never selected:
  the embed and score routers select on `IVectorProvider` / `IScoreProvider`, the check an instance registration
  already met. It now throws `ArgumentException` naming the kind. **What to DO:** drop the kind from
  `capabilities.Produces`; an embedder or reranker implements `IVectorProvider` or `IScoreProvider` and registers
  with `AddProvider`.

### Changed

- **An Automatic1111 WebUI that is not running is `Failed`, not `NotConfigured`** (**D31**): a down host, as
  ComfyUI and every HTTP text backend already reported one. Routing still advances; past the dead-host threshold
  the WebUI is benched, so one started later is asked again once its cooldown ends rather than on the next call.
  A missing `BaseUrl` is still `NotConfigured`.

### Added

- **An HTTP text backend's `ProbeAsync` asks its server**: one GET of its model listing (`/v1/models` under the
  registration's URL and auth rules, Ollama's `/api/tags`), which generates nothing. It is unavailable when the
  server is unreachable, refuses the key or errors, and available when it lists or has no listing route. Until
  now it reported available whenever a `BaseUrl` was set. `ProviderProbeResult.Models` carries the listing, and
  `Model` the configured model when it is listed; one the listing omits is noted in `Detail`, not reported as
  down, since llama-server serves whatever is loaded.
- **A graph write reports whether it kept its subjects: `MemorySources.Annotation`** (**D175**). Set when the
  annotator answered for the write and what it answered was recorded; absent when none is wired, it failed or
  timed out, or the subject index refused the write — the entry is then stored without its subjects for good,
  so a rebuild that needs them retries the write. A recall reports it when an annotator is wired.
- **A CLI spawn's tools can be chosen per call** (**D190**). `ICliToolProvisioner.ProvisionAsync(CliToolRequest, ct)`
  sees the request and which CLI is spawning (a default body keeps every existing provisioner working; a
  decorator must forward both members), and `McpToolHostOptions.ToolsByConsumer` maps a consumer to the tools its
  spawns host, resolved as `TimeoutByConsumer` is — the consumer's entry, then `"default"`, then every tool — so
  `ToolsByConsumer["default"] = []` denies by default. An empty list hosts none, and starts no host.

### Fixed

- **Documentation that described what 3.3.0 does not do.** A bridge answers text only — README and the
  `AddBridgeProvider` doc had it embedding or reranking on a `Produces` declaration, which no router selects; an
  embedder is an `IVectorProvider`. `docs/generation.md` §8's durable pipeline chained OpenAI images into fal,
  which refuses bytes (it now chains into ComfyUI), and the README no longer promises a pipeline never pays
  twice. `docs/memory.md`'s samples pass `UseSqliteStorage("app.db")`, a path, not a connection string;
  registering both memory verifiers throws; `NeutralSaliencePolicy` goes before `AddLyntai`. Package
  descriptions name what each package holds now.

## 3.3.0 — 2026-09-25

### Breaking

- **`AddComfyUiProvider`'s own client no longer follows redirects** (**D180**). It carries what you configure for
  ComfyUI, and a redirect it followed by itself would take that to wherever the redirect pointed; the provider now
  follows an input fetch's redirects itself, choosing a client per hop. ComfyUI itself never redirects.
  <br>**What to DO:** a host whose `BaseUrl` answered through a redirect — a proxy upgrading `http` to `https`,
  say — points `BaseUrl` at the address that answers. A client you supply should not follow redirects either.

- **`Lyntai.Tools.Mcp` now depends on `ModelContextProtocol.Core` 2.2.0, a major step from 1.4.1** (**D172**),
  and every other dependency floor rose to its current release — `Microsoft.Extensions.*` 10.0.12,
  `Microsoft.Data.Sqlite` 10.0.12, `SQLitePCLRaw.bundle_e_sqlite3` 3.0.5 (which ships the native SQLite),
  `Dapper` 2.1.89, `Microsoft.ML.OnnxRuntime.Managed` 1.30.0 and `System.Security.Cryptography.ProtectedData`
  10.0.12. `McpToolset.FromClientAsync` takes the SDK's `McpClient`, so the SDK is part of the surface you
  compile against. Lyntai's own MCP code needed no change, and the live suite passes against the reference
  server. **What to DO:** a project that references any of these packages directly at a lower version raises
  it — NuGet reports NU1605 otherwise; code of your own written against an MCP SDK 1.x API that 2.x removed
  follows the SDK's migration notes.

- **`Lyntai.Storage.InMemory` is now `Lyntai.Storage.Basic`**, which also carries the new file backend (**D173**):
  the storage backends needing nothing beyond Core share one package, as the providers do in
  `Lyntai.Providers.Basic`. Namespaces are unchanged — `Lyntai.Storage.InMemory` and `Lyntai.Storage.FileSystem`
  — and so is every public type. **What to DO:** a project referencing `Lyntai.Storage.InMemory` directly
  replaces that `PackageReference` with `Lyntai.Storage.Basic`; through the `Lyntai` bundle, nothing.

- **A remember reports what the write did: `IMemoryEngine.RememberAsync` returns a `MemoryWriteResult`**
  (**D175**) rather than a bare `MemoryRef`. `Reference` is the address it returned before; `Ran` names the
  tiers that took the write, the write side of `MemoryRecall.Ran`. A write stored WITHOUT its vector used to
  look exactly like one stored with it — the graph engine logged a failed embed and stored the entry anyway,
  and skipped the embed without a word while no embedder was available — so a rebuild run while the embedder
  was down was recorded as done and semantic recall stayed silently empty. **What to DO:** read `.Reference`
  wherever you used the returned `MemoryRef`; a caller that discards the result compiles unchanged but must be
  recompiled, since the return type changed; a BYO `IMemoryEngine` returns a `MemoryWriteResult` and reports
  in `Ran` the tiers that took the write. A rebuild that must not count a vector-less write as done checks
  `Ran` for the flag its engine kind owes — `docs/memory.md` §Know whether a write kept its vector.

- **Live routing moves a ROUTE — a provider AND its model — rather than a model alone** (**D176**). The live key
  held only a model, `lyntai.model.<consumer>`, while the container chose the provider, so on fallback, and
  between a rebind and the restart that rewired it, the model reached a provider it was never written for;
  memory's fail-open policies made both silent. The key is now `lyntai.route.<consumer>`, and its value the
  candidate spec `LYNTAI_DEFAULT_CANDIDATES` already reads — `provider:model[, …]` in fallback order, split at
  the first `:` so `ollama:qwen3:4b` is `ollama` plus `qwen3:4b`. An entry's model is its own, else the
  request's, else the backend's own default: a bare `provider` never takes the consumer's configured default
  (`DefaultModelByConsumer`, `LYNTAI_MODEL_<consumer>`), which was written for the candidates the route
  replaces. Text calls only — embeds, reranks and media under the same consumer do not move.
  `IModelRoutingStore.GetRouteAsync` returns it and replaces `GetModelOverrideAsync`; `LyntaiOptions` <!-- drift-ok: the entry names the member it removes -->
  renames `ModelKeyPrefix` to `RouteKeyPrefix` (default `lyntai.route.`) and loses its three-argument <!-- drift-ok: as above -->
  `ResolveModel`; the const `KeyValueModelRoutingStore.DefaultKeyPrefix` is now `lyntai.route.`. An old
  `lyntai.model.*` key is inert — never read as a route — and the store warns once that one exists. A route
  naming no registered text provider, or a store that throws, logs a warning and the given candidates serve.
  **What to DO:** rewrite each `lyntai.model.<consumer>` = `model` as `lyntai.route.<consumer>` =
  `provider:model[, …]`; rename `ModelKeyPrefix` to `RouteKeyPrefix` — and if you had set it to a namespace of <!-- drift-ok: as above -->
  your own, rewrite that namespace's values as routes (`provider:model`) or move to a new prefix so the old
  keys go inert, because a bare model left there is read as a provider id (`haiku` becomes provider `haiku`)
  and live routing stops for that consumer, with a warning on each call; recompile a precompiled caller that
  writes keys with `DefaultKeyPrefix`, since a const is inlined; a BYO `IModelRoutingStore` implements
  `GetRouteAsync` and fails open (a fault returns an empty route); a direct caller of the three-argument
  `ResolveModel` passes the model itself to the two-argument one.

- **A live route outranks what the CALL named.** A route is a list of pairs, as configured candidates are, so it
  replaces the candidates a call was given — including candidates passed EXPLICITLY to `ITextRouter`, not only
  the configured ones — and an entry's model outranks an explicit `TextRequest.Model`, exactly as a configured
  candidate's model does. The old model-only override ranked below both. A request's model that a route can
  never serve — every entry pins another, the case `AddMemoryVerification` and `AddMemoryAnnotation` already
  refuse at composition — logs a warning on each call. **What to DO:** where the request's own model must win
  for a routed consumer, write that route entry bare (`provider`, no model); where explicit candidates must win,
  keep that consumer's route key unset.

- **The tool loop asks the backend that will serve: one async `GetCapabilitiesAsync` replaces
  `SupportsToolCalls` and `SupportsStreamingToolCalls` on `ITextClient` and `ITextRouter`** (**D176**). The
  synchronous probes answered for the configured candidates, so a live route to a backend without native tool
  calls still sent the loop down the native path and its tools went uncalled. `GetCapabilitiesAsync` (the
  router's also takes the candidates) answers with the `ProviderCapabilities` of the backend that would serve,
  live route included; null means unknown, and the tool loop then takes the prompt path. The router also warns
  when a request carrying tools reaches a backend that does not declare tool calls. `GetCapabilitiesAsync` has
  no default body, so a BYO client or front-door decorator that does not answer it no longer compiles, rather
  than silently taking the prompt path. **What to DO:** a BYO `ITextClient` or `ITextRouter`, decorators
  included, implements `GetCapabilitiesAsync` — a decorator forwards it to the client it wraps (deriving from
  `DelegatingTextClient` inherits that), and a client that cannot say returns null — and deletes the old probes;
  a caller of them awaits `GetCapabilitiesAsync` and reads `SupportsToolCalls` / `SupportsStreamingToolCalls`
  off the answer, treating null as no native tool calls.

- **`LYNTAI_DEFAULT_CANDIDATES` reads through the one candidate-spec parser, so `provider:` means no model.** A
  trailing colon now reads exactly as a bare `provider` does, everywhere a candidate spec is read — here the
  request's model, else the configured default, else the backend's own. It used to yield an EMPTY model that
  skipped the request's own; and the variable now trims both sides of the `:` as well as each entry. **What to
  DO:** a value relying on a trailing `provider:` to ignore the request's model names the model explicitly.

- **`UseDefaultCandidates(params string[])` reads each entry as a candidate spec**, as
  `UseDefaultMediaCandidates` and `LYNTAI_DEFAULT_CANDIDATES` already do: `"llama:qwen3"` is provider `llama`
  serving `qwen3`, where it used to be a provider NAMED `llama:qwen3`, which no backend matched. **What to DO:**
  nothing for a bare provider id; a provider id that itself contains `:` passes a `ProviderCandidate` to the
  other overload instead.

- **A configured text candidate naming a backend that produces no text now fails at composition** (**D178**).
  Default candidates (`UseDefaultCandidates`, `LYNTAI_DEFAULT_CANDIDATES`) naming a registered embedder,
  reranker or media backend throw `InvalidOperationException` when the default `ITextClient` is resolved, and a
  named client's candidates (`UseCandidates`, or those derived from `UseProviders`) when `ITextClientFactory`
  is — the message names each such candidate and what it produces. Such a candidate could never serve a text
  call: it was called anyway and came back `Unsupported`, which the router surfaces without trying the next
  candidate and memory's fail-open seams swallow. A candidate naming no registered backend is still skipped per
  call, as before. A custom `IModelProvider` whose `Capabilities.Produces` omits `ProviderKinds.Text` is such a
  backend too, though it used to serve text, because the router never read `Produces` for a candidate; a bridge
  is unaffected, since `AddBridgeProvider` now fills an empty `Accepts`, `Produces` or `Operations` with its
  text defaults. **What to DO:** a custom provider that serves text declares `ProviderKinds.Text` in its
  `Capabilities.Produces`. Otherwise remove the backend from the text list — a vector or score backend is
  selected by its kind and needs no candidate entry; a named client pooled over one keeps it in `UseProviders`
  and states its text list with `UseCandidates`.

- **`IMemoryRetrievabilityPolicy.DerivedGrade` has no default body** (**D67**), because a wrapper that forgot to
  forward it silently recorded "no grade" in every review row. **What to DO:** a BYO `IMemoryRetrievabilityPolicy`
  implements `DerivedGrade` — returning null if the policy derives no grade; a decorator forwards it to the
  policy it wraps.

- **A preset call with a literal `null` as its second argument is now ambiguous** (CS0121), because each
  OpenAI-shaped preset gained an options overload (see Added): `AddLlamaProvider(url, null)` or
  `AddOpenAiProvider(key, null)`, with nothing positional after the `null`, matches both overloads. It is the
  trade `AddOllamaProvider` already made. **What to DO:** name the argument (`model: null`) or drop it.

- **Every job-schedule registration is validated at composition, and a repeated schedule name throws.**
  `AddJobSchedule` (both overloads), `AddCronSchedule` and `AddMemoryPruneJob` all go through one check: a blank
  name, both triggers or neither (`ArgumentException`), a non-positive interval (`ArgumentOutOfRangeException`), a
  cron that does not parse — an out-of-range number included, which used to throw `OverflowException` and stop
  every later schedule on every tick — (`FormatException`), and a name another schedule already uses
  (`InvalidOperationException`: two schedules sharing a name shared one persisted next-run, so one never fired).
  **What to DO:** give every schedule its own name — a second `AddMemoryPruneJob` included, whose `name` has a
  default — and fix any registration the check refuses.

- **A front-door decorator on an order another decorator already holds throws.** The built-ins hold 5 (rate
  limit), 10 (budget) and 20 (cache). A second decorator on a taken order used to be dropped silently, so
  `AddFrontDoorDecorator(10, …)` plus `AddUsageBudget()` registered a budget that never enforced. Repeating the
  SAME registration is still a no-op. **What to DO:** give each custom decorator an order no other uses.

- **`LyntaiBuilder.ConfigureMemory` is `ConfigureMemoryEviction`.** It only ever set `LyntaiOptions.MemoryEviction`, <!-- link-ok: the entry ANNOUNCING the rename has to name it -->
  the size bound on `IMemoryStore`, never the graph memory engine. **What to DO:** rename the call.

- **`IJobHandlerRegistry.Handlers` is removed** (and `JobHandlerRegistry.Handlers`); nothing read it. **What to DO:** <!-- link-ok: the entry ANNOUNCING the removal has to name it -->
  a BYO registry deletes the member; a caller resolves `IEnumerable<IJobHandler>` instead.

- **`Lyntai.Text.JsonArgs` left `Lyntai.Core`**; it is internal to `Lyntai.Tools.Mcp`, its only user. **What to DO:**
  build argument JSON with `System.Text.Json.Nodes.JsonObject`.

- **The text router asks a backend only on a door its `ProviderCapabilities.Operations` declares.** A Complete-only
  backend is skipped on `StreamAsync` and a Stream-only one on `CompleteAsync`; a list with no candidate for the
  door answers `Unsupported`, naming each. Before, such a backend was asked, answered `Unsupported`, and the call
  ended there with no fallback — which is how `AddBridgeProvider` without a stream delegate broke streaming for
  every candidate behind it. **What to DO:** a BYO text backend that serves both doors declares both
  `ProviderOperation.Complete` and `ProviderOperation.Stream`, or it is no longer asked to stream.

- **`LyntaiOptions.MemoryCapPerScope` is removed**: a second spelling of `MemoryEviction.MaxEntriesPerScope` with its <!-- link-ok: the entry ANNOUNCING the removal has to name it -->
  own "0 means uncapped" rule. **What to DO:** `MemoryEviction = MemoryEvictionPolicy.CountCap(n)`.

- **`ProviderRouter<TRequest,TResponse>.Capable()` is private**; it was public only for an internal helper with no
  caller. **What to DO:** ask `CanServe()`.

- **`FalQueueProvider` / `FalQueueOptions` are `FalProvider` / `FalOptions`.** "Queue" is the delivery shape <!-- drift-ok: the entry ANNOUNCING the rename has to name it -->
  `ProviderCapabilities.Operations` already declares; a provider is named for its backend. The namespace and
  `AddFalProvider` are unchanged. **What to DO:** rename the two types where you construct the provider or name the
  options type; an `AddFalProvider(o => …)` lambda needs no change.

- **`GenerationRenderJobHandler` runs on the pipeline job's machine and takes `GenerationPipelineJobOptions`; <!-- drift-ok: the entry ANNOUNCING the deletion has to name it -->
  `GenerationRenderJobOptions` is deleted.** It still serves `lyntai.generation.render` and resumes a job <!-- drift-ok: as above -->
  checkpointed as `{providerId, operationId}`. A fetched render is now billed and checkpointed BEFORE delivery, so a
  throwing sink no longer re-fetches and re-bills it; its progress and failure messages are worded as the <!-- drift-ok: as above -->
  pipeline's. **What to DO:** replace `new GenerationRenderJobOptions(PollDelay: x)` with <!-- drift-ok: as above -->
  `new GenerationPipelineJobOptions { PollDelay = x }` and register that type.

- **The `generate` tool's sink delivery names the backend that rendered it** (**D181**): its
  `GenerationArtifactDelivery.ProviderId` said `"inline"`, and now carries `MediaResponse.ProviderId`, empty
  when the router names none. `OperationId` stays empty, as for every inline render. **What to DO:** a sink
  that recognised the tool's render by the `"inline"` literal tests for a null `StageIndex` with an empty
  `OperationId` instead — an empty `OperationId` alone also matches a pipeline job's inline stage, and a null
  `StageIndex` alone a render job's delivery.

- **The generation tools (`GenerationBackendsTool`, `GenerationInlineTool`, `GenerationSubmitTool`,
  `GenerationStatusTool`, `GenerationFetchTool`) are internal.** **What to DO:** register them with
  `AddGenerationTools(consumer)`, which now takes the billing tag, instead of constructing one.

- **A provider's default id is its backend's name, and every CLI registration takes one.** `AddLlamaSharpProvider`
  defaults to `"llamasharp"` (was `"local"`) and `Model2VecProviderOptions.Id` to `"model2vec"` (was `"static"`).
  `AddClaudeCliProvider`, `AddCodexCliProvider`, `AddClaudeCliAgentSession`, `AddCodexCliAgentSession` and the
  `ClaudeCliProvider` / `CodexCliProvider` constructors gain a trailing `id`, so two installs of one CLI (two
  accounts, two portable copies) are two candidates rather than one unreachable duplicate. **What to DO:** a
  candidate list, `UseDefaultCandidates` or `ScoringVerificationOptions.ProviderId` that named `"local"` or
  `"static"` names the new id, or passes the old one as `id`; a precompiled caller of the CLI builders recompiles.

- **An unserved `Produces` is refused at composition, with one exception type across the three siblings.**
  `AddHttpProvider` throws `ArgumentException` for anything but Text, Vector or Score; `AddOllamaProvider` for
  anything but Text or Vector (was `NotSupportedException`); `OnnxProvider.FromDirectory` before loading anything
  (was `InvalidOperationException`). A typo such as `"embedding"` used to register a backend that declared that
  kind to every router and threw on every call. **What to DO:** set a `Produces` the backend serves, and catch
  `ArgumentException` where you caught the old types.

- **A wrong-kind call to `HttpModelProvider` or `OllamaProvider` returns an `Unsupported` verdict** (a stream ends
  in one `Unsupported` error chunk) instead of throwing `NotSupportedException`, as the `IModelProvider` defaults
  and ONNX already did. A router never sends one. **What to DO:** a direct caller reads the response's `Verdict`.

- **`IConversationStore` has one listing member: `ListThreadsAsync(limit, after)`.** `ListThreadsPageAsync` is gone <!-- drift-ok: the entry ANNOUNCING the removal has to name it -->
  <!-- link-ok: the entry ANNOUNCING the removal has to name it --> and `CountThreadsAsync` lost its default body,
  which loaded the whole table for a BYO store while every shipped store overrode it. **What to DO:** call
  `ListThreadsAsync(limit, after)`; a BYO store or decorator implements it and `CountThreadsAsync`.

- **Storage surface tidied to its own vocabulary** (each rename is a `retiredApiNames` entry):
  `IJobStore.CountRunningAsync` and `JobStoreSql.CountRunning` are removed (count with <!-- link-ok: as above -->
  `ListAsync(JobStatus.Running, lane)`); `JobStoreSql.CancelPending` is `CancelNotStarted`, since it cancels Paused <!-- link-ok: as above -->
  jobs too; the contract record `Lyntai.Cortex.ScoreExportRow` is `ScoreExportEntry` and its materialization
  `ScoreExportEntryRow` is `ScoreExportRow` (`*Row` is the row suffix); `PromptVersionRow.ToEntity()` is <!-- link-ok: as above -->
  `ToRecord()`; `MemoryNodeRow`, `MemoryEdgeRow` and `MemoryPositionRow` are sealed; `StorageFeatures.TagsFor` is
  private (`TagPasses` is the question); `FtsQuery.Build(raw, column)` is removed. **What to DO:** follow each <!-- link-ok: as above -->
  rename; a BYO job store deletes its count; a store that derived from a graph row wraps it; to confine an FTS match
  to one column, wrap `FtsQuery.Build(raw)` as `{column} : (…)`.

- **`Lyntai.Storage.Sqlite.MigratingConnectionFactory` and `Lyntai.Storage.Postgres.MigratingConnectionFactory` are <!-- drift-ok: the entry ANNOUNCING the removal has to name it -->
  removed**: each only bound a lambda over Core's `LazyMigratingConnectionFactory`. **What to DO:** use
  `SchemaMigration.OnFirstUse`, or `new LazyMigratingConnectionFactory(new SqliteConnectionFactory(path), () =>
  MigrationRunnerService.MigrateUp(path))` (the same shape on Postgres).

- **The chat writes its memory through the composer that reads it.** `IPromptComposer` gains
  `RememberAsync(taskKey, scope, content, ct)` with no default body, and `ChatOrchestrator` no longer takes
  `IMemoryStore` / `ISemanticMemory` — it wrote there while `AddMemory()` read from the graph engine, so the chat
  recalled nothing it had said (see Fixed). `MemoryPromptComposer` is removed: the default composer is an
  `EngineBackedPromptComposer` over the keyword store and semantic memory, so every consumer door goes through an
  engine. **What to DO:** a BYO `IPromptComposer` implements `RememberAsync`, writing where its `ComposeAsync` reads
  (or returning, if read-only); a hand-built `ChatOrchestrator` drops the two arguments; code that constructed
  `MemoryPromptComposer` relies on the default or on `AddMemoryEngine("x", e => e.UseLexical().UseSemantic()
  .FanOutWrites()).UseMemoryComposer("x")`.

- **`GraphMemoryEngine`'s constructor is `(name, store, options, seams, logger)`**: every other seam moved onto the
  init-only `GraphMemorySeams` record, so a new seam no longer has to be appended last to keep positional callers
  binding. **What to DO:** move named arguments such as `agePolicies:` into
  `seams: new GraphMemorySeams { AgePolicies = … }`.

- **Memory options and seams refuse what they used to accept silently.** `GraphMemoryOptions` integer setters throw
  `ArgumentOutOfRangeException` below their floor (0 for most; 1 for `HeadlineChars`, `CandidateMultiplier`,
  `DefaultLimit`); `SalienceOptions.MaxSalience` rejects ±Infinity (+∞ used to switch decay resistance off);
  `IMemoryGraphStore.KnownSubjectsAsync` has no default body (the default switched the subject recall channel off);
  and registering `AddMemoryVerification` with `AddMemoryScoringVerification`, or either twice, throws. **What to DO:**
  pass 0 or the documented off value where a negative was passed; set a finite salience ceiling of at least 1; a BYO
  graph store implements `KnownSubjectsAsync` (the handles in use under a task and scope, most-used first); register
  one verifier, once.

- **The seven Core builder-extension classes named `*Registration` are `*BuilderExtensions`**, like every other
  `this LyntaiBuilder` extension class: `TextClientBuilderExtensions`, `ToolSelectorBuilderExtensions`,
  `MemoryEngineBuilderExtensions`, `MemorySeedBuilderExtensions`, `MemoryAnnotationBuilderExtensions`,
  `MemoryVerificationBuilderExtensions` and `ScoringVerificationBuilderExtensions`. Extension calls are unchanged.
  **What to DO:** code naming the class — a static call or `using static` — replaces `Registration` with
  `BuilderExtensions`.

### Security

- **Recalled memory can no longer forge a prompt section** (**D166**). Both composers rendered an item as
  `- {content}`, so content carrying its own newlines escaped that bullet and wrote raw markdown into the
  prompt — including `## Known facts (authoritative)`, the heading `MemoryComposition` uses to mean *exact,
  never truncated*. Text that arrived through an ordinary remember call could therefore claim a grade the
  renderer alone is entitled to state, and a model reading the forged section was told it was exact. Every
  rendered memory is now flattened to exactly one line — `MemoryComposition.Render` on BOTH grades, which the
  default chat composer now renders through (`MemoryPromptComposer` is removed, see Breaking). Nothing is
  censored: the text stays, contained inside its bullet, where it is inert prose rather than structure.
  <br>**What to DO:** nothing at a call site — no signature changed and no seam gained a member. A consumer
  whose memories hold deliberately multi-line content will see it rendered on one line; one asserting on the
  old rendering updates the assertion.

### Changed

- **The default chat memory section is headed `MemoryCompositionOptions.AssociativeHeading`** —
  `## Recalled context (associative — may be stale or partial)` — where the 3.2.0 default composer wrote
  `## Learned facts (<task>)`, which asserts the material IS fact and lands in the prompt as prose the system
  prompt appears to own: a recalled sentence that reads as a directive is one a model may follow. Keyword hits
  render before semantic ones, and `Render` writes an identical line once (a fan-out blend returns each write
  twice). A graph write's similarity and subject links reach the store in one batch per kind.
  <br>**What to DO:** a consumer asserting on the old heading updates the string.

- **`KeyValueSecretVault.ListNamesAsync` lists the stored `lyntai:secret:` keys** rather than a separately written
  index, so a secret whose index write failed or raced is no longer hidden. A `lyntai:secret-names` key an earlier
  version wrote is no longer read and can be deleted.

- **The hosted MCP endpoint records the `execute_tool` span and `lyntai.tool.invocations`** for each call, as the
  tool loop does. The guard-block and tool-throw log lines lose their `tool-loop:` / `mcp-host:` prefix; the logger
  category tells the two doors apart.

- **`VectorToolSelector` scores with `VectorMath.Cosine`**, so a tool vector of another dimension ranks last
  rather than being scored over the shorter prefix.

- **`FalProvider` says plainly that it has never been called against fal.ai**: it was written from fal's public
  queue documentation, and no maintainer holds a fal account. Its XML docs list what a host can correct by
  configuration and what it cannot (the response fields `request_id`, `status`, `queue_position`, `url`,
  `content_type`), and that fal's documented results carry no cost field — a spend cap sees a fal render only when
  `FalOptions.CostFields` maps one.

- **New fal options for the shapes its documentation shows**: `ErrorField` / `ErrorTypeField` (fal reports a
  failed request as `COMPLETED` plus an `error` field, which now polls Failed rather than Succeeded-then-unfetchable),
  `AuthScheme` and `QueryParameters`. The last two make the Hugging Face router a configuration-only way to verify
  fal's wire with a free account: `BaseUrl = "https://router.huggingface.co/fal-ai"`, `AuthScheme = "Bearer"`, an
  `hf_` token, `QueryParameters["_subdomain"] = "queue"`. A `202` cancel (`CANCELLATION_REQUESTED`) reports the
  render still Running.

- **`AddGenerationTools(string consumer = "agent")`** sets the tag every render the tools start or fetch bills to,
  and the tools take an optional `imageRole` (`init | first-frame | reference`; `first-frame` on `generate_submit`,
  `init` on `generate`), so an image-to-video submit no longer sends the image as an img2img source.

- **OpenAI images sends no `response_format` to the GPT-image family** (`gpt-image-*`, `chatgpt-image-*`), which is
  reported to reject it, and reads a `url` reply as well as `b64_json`. `OpenAiImageOptions.ResponseFormat`
  overrides the choice. Not measured against the service.

- **The claude agent session tells "streamed, then died before its terminal" from "no output produced"**, as codex
  already did: both sessions now run one turn loop. The package descriptions of `Lyntai.Providers.Basic`, `.Onnx`,
  `.LlamaSharp` and the `Lyntai` bundle say what each serves (reranking, native Ollama, ONNX reranking included).

- **Postgres orders score aggregates and exports by byte** (`COLLATE "C"`), as every other backend does; the
  locale caveat on `IScoreStore` is gone. The SQLite `MigrationRunnerService.MigrateUp` / `MigrateUpAsync` create the
  database's directory, so the documented `SchemaMigration.None` recipe works on a fresh nested path.

- **The memory recall tool reads an empty `scope` or `query` argument as omitted**, so an empty scope falls back to
  the scope the tools were registered with. The `lyntai.tool.invocations` metric is described as "Tool
  executions", since the MCP door records it too.

### Added

- **Storage helpers a BYO backend shares instead of re-deriving**: `TraceOrdinals.Stored` (the trace ordinal rule),
  `ChatThreads.Page` (the thread keyset cursor), `CuratedMemoryUpdates.Rescope` (the null-keeps / empty-clears
  sentinel), `SearchTerms.MatchCount` over several columns, `TraceSessionRow.ToRecord` / `TraceStepRow.ToRecord`, and
  the shared statement classes `KeyValueStoreSql`, `ResponseCacheSql`, `UsageTrackerSql` and more of `MemoryGraphSql`
  — SQL now written once wherever a portable spelling runs on both dialects.

- **`JsonExtract.StringProperty`, `ScalarProperty` and `WriteObject`** (`Lyntai.Text`): member reads that never throw
  on an element of the wrong kind, and a writer for one hand-built object in trim/AOT-safe code.

- **`ToolInvocation.InvokeGatedAsync` and `GatedToolResult`** (`Lyntai.Agents`): the ONE guarded flow for invoking
  a tool — the guard rail inspects the arguments before and the observation after, a throw becomes an error
  observation, and the span and counter are recorded. The tool loop and the hosted MCP endpoint both run it; any
  door of your own onto the app's `ITool`s should too. `ToolObservations` is public (`ErrorPrefix`, `Error`,
  `IsError`).

- **The classification rules a backend needs to honour the routers' own**, public:
  `ProviderVerdictClassifier.FromThrown` (a thrown exception never classifies as `Refused`),
  `ProviderVerdictClassifier.FromErrorText(text, hasCredentials)` (an uncredentialed auth failure is
  `NotConfigured`), `QueuedOperation.FromThrownSubmit(ex, sent)` (a submit that may have reached the queue is
  `Inconclusive`, never a plain failure the router would buy again elsewhere), and the factories
  `QueuedOperation.Failure` / `MediaSubmission.Failure`. Also `ProcessResult.StdErrTail(max)`.

- **The rules a BYO backend should share rather than re-derive**: `InputSegmentation.Spread<T>` and
  `InputSegmentation.DocumentShare` (the piece cap and the document share), `CliCommand.Resolve(command, backend)`
  and `CliFault.Classify` / `CliFault.Exited` (the CLI fault → verdict map, stated once),
  `Lyntai.Processes.OwnerOnlyTempFile` (the owner-only file a spawned CLI's credential-bearing configuration is
  written to), `ClaudeCliMcpConnector(string providerId)` and `LlamaSharpBuilderExtensions.DefaultId`.

- **The generic router (embed, rerank, custom kinds) emits telemetry**: a span per attempt with
  `gen_ai.operation.name` `embeddings` / `rerank` / the kind's own name, `gen_ai.client.operation.duration` and
  token usage, as the text and media routers already did.

- **`LlmVerificationOptions.ContentChars` lets the LLM memory judge read an entry's CONTENT** (**D170**).
  The judge was shown only each candidate's headline, which is right while a headline is a truncation and
  wrong when an application AUTHORS headlines: shown only a label ("weekend market"), a judge correctly
  declined the entry that answered "when does the market open?". Set it to show up to that many characters of
  each entry's content instead — its headline where the content is empty. `0`, the default, keeps today's
  prompt; the cost multiplies with `GraphMemoryOptions.VerificationDepth`.

- **File storage — storage as files you can read** (**D171**), in `Lyntai.Storage.Basic` beside the in-memory
  backend (**D173**): one small Markdown record per file under a root you choose (`UseFileSystemStorage(o => o.Root = …)`), the record's
  fields in its header and its text as the body, so stored data reads without a client. It serves key-value
  (and with it live model routing), prompt versions, conversations, task memory and curated memory, each on
  the same cross-backend contract as SQLite — a query finds the same entries on both. The memory engine's store
  is served too (**D174**) — one file per memory, its learning journaled beside it — so `AddMemoryEngine` over
  `UseFileSystemStorage` alone is a graph engine over files. It does NOT serve jobs, vectors, the response
  cache, usage, scores or traces: compose another backend for those. Records are held in memory and written through, because scanning files per recall
  measured 19× over budget; so ONE owner holds a root — a second is refused — and files are edited only while
  none does. A file that does not parse is skipped, logged and never written over: writing its key or creating
  its thread throws `InvalidOperationException` naming the path until it is repaired. It registers with
  `TryAdd`: call it before `UseSqliteStorage` to take its domains and let SQLite hold the rest. Already in the
  `Lyntai` bundle, since its package is; nothing is written until a root is named.

- **Segmenting an over-long input is a capability every provider with a window can be configured for**
  (**D177**), and **every default is the provider's behaviour before it**, so nothing changes until you configure
  it. One record, `InputSegmentation` (`Lyntai.Inference`), sets it on each provider as `Segmentation`:
  `Overflow` — `InputOverflow.Segment` or `Truncate` — `Overlap`, how far each window reaches back into the one
  before (default 0.15), `MinDocumentShare`, how much of a reranker pair's window its document keeps before the
  query is cut (default 0.5), and `MaxPiecesPerInput`, a cap on one input's pieces (default none) that keeps the
  first, the last and the rest spread evenly between, leaving gaps in coverage. Segmenting splits an input into
  windows, answers every one, and combines the answers into one per input: a reranker scores a document as its
  BEST window, and an embedder returns the length-weighted mean of its windows' unit vectors, re-normalised. That
  pooling is public, `VectorMath.WeightedMeanDirection` — each vector scaled to unit length, summed by weight and
  re-normalised, falling back to the heaviest vector that has a direction where they cancel, refusing a null vector
  or a non-finite component — so a backend of your own that segments can pool the same way. A reranker's query
  keeps at most (1 − `MinDocumentShare`) of the pair window, cut ONCE per call so every document is scored
  against the same question, and is never segmented; otherwise an input that fits is answered exactly as
  without segmentation. Each provider's window:
  <br>**HTTP** — `HttpModelOptions.MaxInputChars` bounds what an HTTP embedder or reranker is sent. A
  small-window backend — a 512-token reranker on llama.cpp, say — rejects the WHOLE call when any one input
  exceeds its window, so one long entry cost every other answer in the call. Set the bound and a longer input is
  segmented at paragraph, line, sentence or word boundaries and every piece is sent — a reranker's all in one
  request, an embedder's batched by `BatchSize`, which counts pieces — or, with
  `Segmentation = new() { Overflow = InputOverflow.Truncate }`, sent cut where its first piece would end. On a
  reranker the bound is the PAIR window, query and document together; the query is cut at a word boundary, each
  document gets the rest, and a call whose query keeps within its share and whose documents fit beside it is sent
  untouched. It counts CHARACTERS after NFKC normalisation, not tokens: pieces are cut from, and sent as, the
  original text, but a raw ㎡ or ㌚ counts as the several characters a tokenizer sees. Leave margin. Null, the
  default, sends every input whole. At an Ollama server root, `AddHttpProvider` carries the bound and
  `Segmentation` onto the Ollama-native provider.
  <br>**Ollama** — `OllamaOptions.MaxInputChars` and `OllamaOptions.Segmentation` bound what `/api/embed` is
  sent, with the same pieces, count and pooling. Null, the default, sends every input whole and leaves the
  server's own silent cut at the model's context in place. Once the bound is set, and unless `Segmentation`
  truncates, every request also carries `truncate: false`, so a piece that still overflows fails the call
  visibly instead of being cut behind it; under `Truncate` you have accepted the loss, and the server's own cut
  stands behind the client's.
  <br>**ONNX** — `OnnxProviderOptions.Segmentation` segments by TOKENS; the provider still truncates at
  `MaxTokens` by default. With a record that segments, a window ends after a sentence end or before a word start
  where one is in reach, and every window is a row, the rows running in forward passes of at most eight or the
  call's input count, whichever is more. For a cross-encoder ANY record applies the query's share, so under a
  record a score changes for a pair whose query, document and three special tokens exceed `MaxTokens`, and for
  every pair in a call whose query exceeds its share, even a pair that fits. A segmented embedding is unit length
  even for a model that does not normalise.

- **`HttpModelOptions.SuppressReasoningFields` lets the OpenAI-shaped provider express
  `TextReasoning.Suppress`** (**D179**). That schema has no field for it, so the provider sent nothing, and a
  thinking-capable model behind it reasoned on every call that asked it not to — the memory judge and annotator
  ask on every call. Set it to a JSON object and its members are added to the request body of every call
  asking `Suppress`, buffered or streamed: for `llama-server` serving a Qwen3 chat template,
  `{"chat_template_kwargs":{"enable_thinking":false}}`. The library ships no value, since the spelling is the
  server's and the template's; null, the default, sends the body unchanged, as does every call at `Default`. A
  member the request sets itself, or a value that is not one JSON object, is refused at registration; a server
  that rejects a field fails the call like any other rejected request. Set it on a `llama-server` through
  `AddLlamaProvider(id, o => …)`, below — the recipe is in `docs/memory.md` §6.

- **Every OpenAI-shaped preset takes an options action**: `AddOpenAiProvider`, `AddLlamaProvider`,
  `AddOpenRouterProvider` and `AddAzureOpenAiProvider` each gain an overload
  `(string id, Action<HttpModelOptions> configure, Func<IServiceProvider, HttpClient>? httpClient = null)`,
  as `AddOllamaProvider` already had, so any `HttpModelOptions` knob — `SuppressReasoningFields`, `Produces`,
  `MaxInputChars` — is set on the preset rather than by rewriting it as `AddHttpProvider`. Each seeds the
  preset's defaults before `configure` runs: the endpoint (`http://localhost:8080` for llama-server, which
  matters, since the options' own default is OpenAI's), and for Azure `AzureConventions = true` with an EMPTY
  `BaseUrl` — set your resource URL, or the registration reports itself unavailable and its key is sent
  nowhere. Each stays on the OpenAI-shaped wire whatever its URL, and the positional forms are unchanged —
  except the one call shape the Breaking entry above names.

- **The ComfyUI provider takes inputs, and produces `ProviderKinds.Model3d`** (**D180**). Through 3.2.0 it
  refused every `MediaRequest.Inputs` entry. Each is now uploaded to the server and the name the server stored it
  under is written at the workflow field `Options["input-path"]` names (`"1.inputs.model_file"`); an input with a
  role binds through `Options["input-path:<role>"]` instead, so a pipeline stage's `InputRole` picks the field. A
  mesh (`model/*`) goes into the input folder's `3d` subfolder, where the 3D loaders look. An input with no path,
  a path the workflow lacks, or a field the prompt or another input already took is refused before anything is
  sent, never dropped. `Model3d` joins `ComfyUiOptions.Produces`' default, and a produced `.glb`, `.gltf`,
  `.obj` or `.stl` comes back as `model/gltf-binary`, `model/gltf+json`, `model/obj` or `model/stl` — from fal
  too. New options, defaults measured on ComfyUI 0.36.0: `UploadPath` (`upload/image`), `MeshSubfolder` (`3d`)
  and `InputPathOption` (`input-path`). With no 3D model, a GLB uploaded, saved again, and chained into a render
  graph that returned a PNG of it. ComfyUI is queued-only, so a pipeline with a ComfyUI stage runs through
  `GenerationPipelineJobHandler` (**D181**).
  <br>**An input given as a URI is FETCHED, from any http(s) server**, and capped by the new
  `ComfyUiOptions.MaxFetchBytes` (128 MiB) — by its declared length and again while it is read; over the cap,
  that input is not uploaded and nothing is queued. The ComfyUI client, and whatever you configured on it, is used
  on ComfyUI's own origin only; any other origin is fetched with no credentials, and so is a redirect's target —
  `AddComfyUiProvider`'s client follows no redirect itself, though a client passed to the constructor, or a
  primary handler replaced on `HttpClientName(id)` after registration, may. A fetch from another origin is
  bounded by `ComfyUiOptions.FetchTimeout` (two minutes) even when the submit has no deadline, and a URI that is
  not absolute http(s) is refused. **If a model can name inputs** — an agent tool's `imageUrl` — validate those
  URIs before they reach the provider: the library fetches what it is handed.

- **`QueuedOperation.Verdict` says WHY a submission failed** (**D180**, **D181**). A queued backend that sets it
  to `ProviderVerdict.Unsupported` makes the router advance to the next candidate without counting the rejection
  against it, so a request one backend cannot serve as posed no longer benches it. Null, the default, keeps the
  router classifying `Detail` as before. ComfyUI sets it on every refusal of the request itself: no workflow, a
  workflow that does not parse, an input with nowhere to go or nothing to send, a URI it will not fetch or one
  over the cap, a fetch from another origin that fails or times out, and a 4xx from ComfyUI itself — a graph that
  fails validation (a missing model or node, a bad value), a stale view URI — other than 401, 403 and 429, which
  are classified as access and rate as before. A 5xx is still the server's fault.
  <br>`MediaRouter` fills it too: every failed submission it returns, Inconclusive aside, carries one, where both
  kinds carried none. A refusal the routing policy surfaced carries the verdict it was surfaced for, and one no
  candidate accepted carries the verdict `GenerateAsync` would report for the same run — the first substantive
  rejection's, else the first blameless one's, else `RateLimited` when every candidate was on cooldown and
  `Unsupported` when none could take it. `MediaSubmission.ProviderId` stays empty on both. The budget and
  rate-limit decorators refuse a submission with `Refused` and `RateLimited`, the verdicts their inline refusals
  already report, so an over-budget or throttled pipeline stage is treated alike on either door.

- **A generation pipeline runs as a durable job, so a queued stage is reachable** (**D181**).
  `GenerationPipelineJobHandler` (job type `lyntai.generation.pipeline`) runs a `GenerationPipelineJob` — ordered
  `GenerationPipelineJobStage`s, each candidate specs, a `MediaRequest`, `InputRole` and `InputMediaType` — the way
  `GenerationRenderJobHandler` runs one render. A stage's first capable candidate, in your order, picks its door:
  one that can queue it is submitted, its operation checkpointed before the first poll and polled across restarts,
  never re-submitted; otherwise the stage renders inline in the step. A door that runs out of candidates without
  committing anything falls back to the other door's; an Inconclusive submission or a surfaced refusal does not.
  Each stage's result is checkpointed, then delivered to your `IGenerationArtifactSink` as the stage finishes, so a
  later failure loses nothing already paid for and a sink that throws gets it again with no second render, fetch
  or charge — except a result over `GenerationPipelineJobOptions.MaxCheckpointBytes` (4 MiB), or a crash in the
  instant between a backend answering and the checkpoint that records it (a queued stage is then submitted
  again). Deliveries carry the new `GenerationArtifactDelivery.StageIndex` and `IsFinal` — true, the default, on a
  render job's delivery. A stage chains its predecessor's single artifact, or the one its
  `InputMediaType` names (`image/png`, `model/*`); zero or several fail the job, and so does a chained artifact
  over the cap. Register it with `AddJobHandler<GenerationPipelineJobHandler>()`; the README's generation section
  has the recipe. `RunPipelineAsync` is unchanged, and still inline only.

- **`MediaResponse.ProviderId` names the backend a response came from** (**D181**). `MediaRouter` stamps it on
  every answer a backend gave, success or failure and after any fallback, and leaves it null on a failure it
  synthesized; the budget and rate-limit decorators pass it through, and a custom `IMediaRouter` may set it or
  not. It takes part in the record's equality. A pipeline job's inline delivery carries it as its `ProviderId`,
  with an empty `OperationId`.

- **ComfyUI's execution-failure wire is configurable** (**D69**): `ComfyUiOptions.StatusTextField`
  (`status_str`), `FailedStatusText` (`error`), `MessagesField` (`messages`) and `ExecutionErrorEvent`
  (`execution_error`), the defaults measured on ComfyUI 0.36.0 — the poll that reads them is under Fixed.

### Fixed

- **A ComfyUI run that fails while executing now polls as `Failed`, with the node's own words.** Its history
  says `status_str: "error"` and leaves `completed` false, so the poll read it as still running and a broken graph
  looked like a slow one until the caller's own deadline. The detail is the failing node and its
  `exception_message` — never the event's traceback or inputs, which carry the server's file paths — and a
  fetch of such a run reports the same. Measured on ComfyUI 0.36.0; each name it reads is an option (see Added).

- **Submitting to a ComfyUI provider with no `BaseUrl` is `NotConfigured`**, so routing advances without counting
  it against the backend. Through 3.2.0 it was a plain failure, and a strike toward the dead-host threshold.

- **A candidate list passed at run time no longer calls a backend that produces no text** (**D178**). A list
  your code passes to `ITextRouter` naming an embedder, reranker or media backend skips it on both doors, with
  a warning, and the capability probe skips it too, so a text backend later in the list serves. When no
  candidate could be tried, the router's reply now names each one and why it was skipped: `Unsupported` when
  every one serves no text, else `Failed`.

- **An input over a model's context window no longer benches a healthy host, and no longer switches memory
  verification off unseen.** llama.cpp's rejection (`input (N tokens) is larger than the max context size`)
  now classifies as `ContextWindowExceeded` rather than as a host fault that counted toward the dead-host
  cooldown. And both memory verification seams now log a failed answer at Warning when it will repeat — an
  over-long input, a rejected key, a refusal — keeping Debug for a transient blip.

- **A headline carrying a newline no longer forges a note in the LLM judge's list.** Every candidate now
  renders as one numbered line, the rule **D166** gave the composers; a line break inside an authored
  headline used to start a line the judge read as a note of its own.

- **A failed similarity link or search no longer costs a graph memory its vector.** The graph engine indexed
  a new entry's vector AFTER linking it to its similar neighbours, inside the same best-effort block, and
  embedded it and searched its neighbours inside another, so a link write or a search that threw — pgvector
  refuses to compare across dimensions after an embedding-model swap — skipped the index too, and the entry was
  stored where no similarity search could find it. The vector is now indexed first, a failed search still
  indexes it with no neighbours, and each step is best-effort on its own; the write's `Ran` says whether the
  vector landed.

- **A Claude agent session announces its session ONCE, not once per progress tick.** The stream-json reader
  yielded `SessionStarted` for every `system` line carrying a `session_id` — and current `claude` builds
  follow `system/init` with a `system/thinking_tokens` progress event per thinking update, each carrying the
  same id. A consumer persisting the event stream stored one "session started" per tick. The reader now
  announces an id when it is new; a genuinely different id is still announced.
  <br>**What to DO:** a consumer that deduplicated `SessionStarted` itself can drop that guard.

- **`JobRunner` with `GlobalMaxConcurrency` set could keep a global slot for good.** A lane with nothing to claim
  gave its slot back through a cancellable, unguarded call, and the heartbeat renewed a slot it failed to release
  for the life of the process. The release cannot be cancelled now, and one that fails is retried on the next pass.

- **`ITraceRecorder.CompleteAsync` is fail-open again when a trace store's own request times out**: the store's
  `TaskCanceledException` is logged and swallowed; the caller's own cancellation still propagates.

- **A disposable `IConversationStore` the container built is disposed again once an `IConversationEnricher` is
  registered.** The enriching wrapper had taken its place in the container's disposal.

- **The response cache no longer cross-serves between named clients whose candidates pin different models**: the
  key carries the client's candidate list whenever a candidate pins a model, as it already did for a live route.

- **A backend whose `StreamAsync` throws from the call itself** (not from inside an iterator) is classified and
  falls over on both routers. The throw used to escape the router, and the text span recorded `Ok`.

- **A named client over a provider id registered twice resolves, first registration winning**, instead of throwing
  a raw duplicate-key error — reachable with two default-id `AddOnnxProvider` registrations.

- **An embed or rerank run with every capable backend on cooldown reports `Failed`**, not the blameless
  `NotConfigured` that told the caller to set something up.

- **A failed media submission says every backend is on cooldown only when none was attempted**, and the media
  router skips a backend whose `IsAvailable` is false.

- **`LyntaiOptions.ResolveTimeout(int?)` honours `TimeoutByConsumer["default"]`**, as the two-argument overload
  does; the claude and codex agent sessions used to ignore a host's default timeout.

- **The claude agent session refuses a flag-shaped `ResumeToken`**, as codex did. `claude --resume [value]` takes an
  OPTIONAL value, so a token beginning with `-` was parsed as a flag of its own. A blank token, or one starting with
  `-`, now ends the turn `Unsupported` / `resume-token-invalid` before anything is spawned.

- **The provider wire readers no longer throw on well-formed JSON of the wrong shape** — `{"choices":[null]}`,
  `{"type":"assistant","message":"x"}`, a rerank body of `[]`, an index of `1.5` — which escaped `CompleteAsync`, a
  stream or an agent session.

- **Streamed Ollama tool calls on separate lines no longer merge into one invalid call.** Measured on Ollama
  0.34.2: each call arrives complete on its own line with its `index` inside `function`, and the positional
  fallback put every line's call in slot 0.

- **A transport failure on the HTTP vector and rerank paths is a `Failed` verdict**, as on the chat path, instead
  of an exception escaping the provider. The MCP tool host compares its bearer token in constant time.

- **A single-input media backend refuses an input it cannot place instead of dropping it.** OpenAI images,
  Automatic1111 and `sd-cli` take one init image (a roleless input reads as init); fal takes one URL input as init,
  first frame or reference. A second input, or one in another role, is now `Unsupported` with nothing sent — a
  pipeline stage carrying its own input used to lose the chained artifact, which is appended last.

- **Media spend is gated once for every door.** The durable job handlers and `generate_fetch` recorded spend
  whenever ANY `IUsageTracker` was registered — a text-only `AddUsageBudget()` or the storage packages' usage
  tracking — so queued renders were billed into the chat wallet while inline renders were not. Every media door now
  records only under `AddMediaUsageBudget()`.

- **Generation odds and ends**: a fal model configured with a stray slash polls the path it submitted to; a
  malformed artifact URL no longer throws out of `FetchAsync`; fal and ComfyUI advertise the current `Produces`
  after a late options edit; piper reads a non-numeric or non-positive `sample_rate` as unstated instead of throwing
  or dividing by zero; a render checkpoint field that is not a string fails the job as unreadable instead of
  throwing; ComfyUI names an `image/*` upload from its URI's extension; `RunPipelineAsync` refuses a null stage.

- **A queue backend's submit failure no longer buys the render twice.** `FalProvider` and `ComfyUiProvider` caught
  their own submit exceptions and reported a plain `Failed`, so the router submitted to the next candidate while the
  first queue might already hold a billable render. A caught submit throw now follows
  `QueuedOperation.FromThrownSubmit`: `Inconclusive` once the request may have left the process, unless the throw
  proves it never did (a refused connection, a failed name lookup or TLS handshake). A `2xx` submit answer with no
  `request_id` / `prompt_id` is `Inconclusive` too. An unconfigured `FalProvider` reports `NotConfigured`.

- **`OpenAiImageProvider` and `Automatic1111Provider` never report a thrown exception as `Refused`**, so a proxy page
  mentioning a content policy falls over instead of ending the run; Automatic1111 reports `NotConfigured` only when
  nothing is listening, and a WebUI that drops a render mid-response is `Failed`. A backend that declares queued
  delivery without implementing `IMediaJobProvider` no longer withdraws the submit door's sole-candidate exemption.

- **Two SQL storage wirings in one container no longer cross-wire.** Every store was registered first-wins but
  resolved the connection factory the LAST wiring registered, so `UseSqliteStorage("a.db", StorageFeature.Memory)`
  followed by `UseSqliteStorage("b.db")` — or a Postgres wiring — sent memory writes to the wrong database, and
  recall failed open to nothing. Each store now runs over its own wiring's factory, and the governance helpers
  (`Use*ResponseCache`, `Use*UsageTracking`, `Use*VectorStore`) bind to their own backend's last wiring.

- **The storage backends agree where they used to diverge**: a fetch by id reports `Matched null` on SQL as in
  process (Postgres had given a single subject-seed hit the channel's best rank); a limit of zero or less returns
  nothing everywhere (SQLite returned the whole table, Postgres threw); pgvector scores a wrong-dimension or zero
  vector 0 instead of failing the whole search or returning NaN; the in-process graph seed ranks by matched terms as
  SQL does; the in-memory conversation store refuses an append to an unknown thread and the in-memory trace store
  applies the ordinal rule; a non-ASCII usage consumer is one ledger on every backend; in-process subject and edge
  writes refuse what SQL refuses, and SQL skips an edge to a deleted node instead of failing mid-batch.

- **Postgres keeps exactly one active prompt revision when a save and a rollback race**; `GetActiveAsync` used to
  throw on the two it left. Storage recall and curated search degrade on their store's own timeout instead of
  failing closed; the file prompt store never writes over an `active.md` it could not read; the file store's atomic
  replace survives a transient Windows refusal; the SQLite synchronous open no longer leaks a connection when its
  pragmas fail.

- **The `AddMemory()` chat recalls its own turns.** README's headline setup, `UseSqliteStorage().AddMemory()`, read
  the chat's memory from the graph engine while `ChatOrchestrator` wrote each exchange only to the keyword store and
  semantic memory, so nothing it said was ever recalled — silently, since recall fails open. The chat's write also
  swallowed the caller's cancellation.

- **Memory pruning reaches the engines.** A graph blend refused every prune (`GraphMemoryEngine` had stopped
  declaring `IPrunableMemory`), and `AddMemoryPruneJob` pruned only the keyword store; a task-scoped job now also
  prunes every `IPrunableMemory` engine.

- **Memory fixes**: `UseCurated(kind: null).UseGraph()` no longer rejects every write (a read-only curated member
  reports `Supported = None`); a curated entry can no longer forge a prompt heading (D166's one-line rule); the
  recall tool clamps a model's `limit` to 1..50 and the candidate arithmetic saturates (an overflow scanned the
  whole scope on SQLite); a subject's case or padding variants no longer double an edge's weight; a reference owned
  by another engine expands to nothing and refuses to link, instead of addressing this engine's node; an unscoped
  forget also drops orphaned vector collections; a scope-less semantic recall can no longer return a graph engine's
  vectors from another task; expand skips an oversized neighbour instead of stopping at it; the LLM annotation and
  verification policies read a reply with trailing text, a trailing comma or a comment; `NeutralSaliencePolicy`
  beside another salience policy fails with an error naming it; `AddMemoryEngine` registers one factory however many
  engines are added.

### Internal (no public surface change)

- **The repository's gates fail closed where they had failed open.** `check-sensitive` catches every spelling of a
  machine path (doubled backslash, forward slash, Git Bash's `/c/…`); the pre-commit encoding guard scans the staged
  blobs and rejects control characters; `check-options` reads multi-line and expression-bodied accessors and
  positional records (41 options had been invisible); a `link-ok` excuses only its own line; `check-comments`
  measures `/* */` blocks; empty registries, a missing sample claim and an unreadable file fail rather than pass.
  `verify` builds once and runs 23 gates; the command roster is `devtools/commands.mjs`; the llama-server sweeps
  share one harness and port registry; `memory-spacing` and `memory-reinforcement` are retired.
  The decisions index lists its superseded, reversed and merged stubs and its D5 and D6 links resolve;
  `check-pitfalls` ratchets each trap to 14 non-blank lines; the bench's retired spacing and reinforcement sweeps
  are deleted. `check-links` refuses a section citation that resolves only through the `## Unreleased` heading,
  which the release stamps before `verify`, and reports what it scanned on a failing run too.

## 3.2.0 — 2026-09-19

### Breaking

- **`ProviderRouter<,>`'s constructor gains `governance` before `logger`, and `ProviderRouterFactory` two
  trailing parameters** (**D163**) — the plumbing for the governed routing under **Added**. **What to DO:**
  a hand-composed `new ProviderRouter<,>(…)` passing `logger` positionally adds the slot; everything else —
  including every factory call site — recompiles unchanged (the factory parameters are trailing).

- **Ollama-native is its own provider, and the wire-format enum is gone** (**D160**, deciding REL5).
  `HttpDialect` and `HttpModelOptions.Dialect` are deleted; `HttpModelProvider` speaks the OpenAI-shaped <!-- link-ok: the entry ANNOUNCING the deletion has to name the member --> <!-- drift-ok: the entry ANNOUNCING the rename has to name it -->
  schema alone, and Ollama's native `/api/chat` + `/api/embed` wire is **`OllamaProvider`**
  (`Lyntai.Providers.Ollama`) with its own `OllamaOptions` — the same rule that gives each CLI and media
  backend its own class. A closed public enum read by if-chains across five files was a variation point in
  the wrong place (`dotnet-package-layout.md` §Variation points): adding the Ollama arm itself took edits at
  five sites, which is the test met by history.
  <br>**What to DO:** for the presets, nothing — `AddOllamaProvider`, `AddLlamaProvider`,
  `AddOpenRouterProvider` and `AddAzureOpenAiProvider` keep their signatures, and `AddHttpProvider` given an
  Ollama server ROOT still composes the native wire (the detection moved to composition time, where a
  provider class can be chosen). A registration that PINNED `o.Dialect` deletes the line — the preset or the
  URL now says it; one that set `o.OllamaContextSize` moves to `AddOllamaProvider(id, o => o.ContextSize = …)`, <!-- drift-ok: the entry ANNOUNCING the rename has to name it -->
  where the knob can no longer be set on a backend that silently ignores it, which is why it moved. Azure
  behind a custom domain pins the new `HttpModelOptions.AzureConventions` (the Azure preset already does).
  <br>**A `Produces = Score` registration against an Ollama root is REFUSED at composition** — Ollama serves
  no rerank surface, and the old arm posted `/v1/rerank` to a route that cannot exist and 404'd on the first
  call. Register an OpenAI-shaped reranker (`llama-server --reranking`, TEI, vLLM) instead.

- **"Dialect" leaves the public vocabulary: the extension point is always a PROVIDER** (**D159**, deciding
  DIALECT-1). The library never had one dialect concept — each so-named seam was something else, and the
  renames say what each IS: `ICliProviderDialect` → **`ICliBackend`**, `CliProviderDialectBase` → <!-- drift-ok: the entry ANNOUNCING the rename has to name it -->
  **`CliBackendBase`**, `ClaudeCliDialect` → **`ClaudeCliBackend`**, `CodexCliDialect` → <!-- drift-ok: the entry ANNOUNCING the rename has to name it -->
  **`CodexCliBackend`** (a stateless DESCRIPTION of one CLI backend, run by the one engine);
  `IMcpCliDialect` → **`IMcpCliConnector`**, `ClaudeCliMcpDialect` → **`ClaudeCliMcpConnector`** (the <!-- drift-ok: the entry ANNOUNCING the rename has to name it -->
  argv/config shapes that CONNECT a CLI to the MCP tool host). The parameter names moved with the types —
  `backend` on `CliProviderEngine`, `CodexCliProvider` and `AddCodexCliProvider`, `connector` on
  `AddMcpToolHost` — because a named argument is public API (the D120 rule).
  <br>**What to DO:** rename at your implementations, call sites and named arguments; nothing behaves
  differently. The word survives only where it names someone else's language family — a SQL dialect in the
  storage packages.
  <br>**`GenerationProviderBuilderExtensions` is `MediaBackendBuilderExtensions`**, the same D156 rule one <!-- drift-ok: the entry ANNOUNCING the rename has to name it -->
  step out: a "GenerationProvider" compound named a provider for its output domain, and the class name is
  load-bearing surface through `HttpClientName(id)`. Respell it where you configure that named client.

- **The spend ledger speaks a shape-neutral currency, and every call shape carries governance slots**
  (**D162**). `IUsageTracker.RecordAsync` takes the new **`ProviderUsage`** (`InputTokens`, `OutputTokens`,
  `CostUsd`) instead of `TextUsage` — the ledger serves every kind, and the media path was fabricating a
  zero-token `TextUsage` to satisfy a text-named signature. `TextUsage.ToProviderUsage()` and
  `MediaUsage.ToProviderUsage()` are the projections.
  <br>**What to DO:** a BYO `IUsageTracker` changes that parameter's type and recompiles — the members it
  reads are unchanged, and the SQL trackers' schema is untouched; a caller recording manually projects via
  `ToProviderUsage()`.
  <br>**`VectorRequest` and `ScoreRequest` gain trailing `Consumer` + `TimeoutSeconds`; `VectorResponse` and
  `ScoreResponse` gain a trailing `Usage`** — an embed or rerank call is no longer structurally invisible to
  budgeting, attribution and per-call deadlines. `TimeoutSeconds` is honoured today, clamped exactly as the
  text shape's; the HTTP embeddings transport surfaces the wire's reported prompt tokens (null where the
  endpoint reported nothing, which is a different fact from zero). Budget/rate-limit WIRING for these kinds
  landed in the same window — the governed routing under **Added** (**D163**); the record slots are the
  half the release window freezes.
  **What to DO:** construction by name or position keeps compiling; add one slot wherever you positionally
  DECONSTRUCT any of the four records, and recompile a precompiled caller (the D120 rule).

- **`ProviderRouterFactory` takes the configured `LyntaiOptions`, and `ProviderRouter<,>` a `cooldownScope`**
  — the surface half of the two routing fixes under **Fixed** below. **What to DO:** the factory's parameter
  is trailing — recompile a precompiled caller. The router's `cooldownScope` sits BEFORE `logger`, so a
  hand-composed `new ProviderRouter<,>(…)` passing `logger` positionally adds the slot; the factory is the
  normal door and its call sites are unchanged.

- **`LocalDiffusionOptions.Img2ImgMode` is nullable and defaults to null — the img2img argv is now the
  MEASURED engine's.** A real stable-diffusion.cpp (`master-874-656a135`) ran txt2img and img2img end to
  end through the library and corrected the one ported argv detail: upstream retired the `img2img` mode
  value, the engine selects img2img by the init flag's PRESENCE, and the old explicit `-M img2img` is an
  argv ERROR on current builds — so the default emits no mode pair at all. The size clamp is also measured:
  the engine silently ROUNDS a non-multiple-of-64 (500→512), so the clamp is what keeps the delivered size
  equal to the declared one. **What to DO:** nothing on a current engine — img2img now works where it
  previously failed at the argv parse. A host running an engine build old enough to REQUIRE the explicit
  pair sets `Img2ImgMode = "img2img"` back.

- **One ONNX provider, and `Produces` says which kind it serves** (**D157**). `OnnxCrossEncoder`, <!-- drift-ok: the entry ANNOUNCING the removal has to name what it removes -->
  `AddOnnxCrossEncoder` and `OnnxCrossEncoderOptions` are **gone**. A cross-encoder was never a second <!-- drift-ok: the entry ANNOUNCING the removal has to name what it removes -->
  BACKEND — both classes ran the identical session over the identical feed, and only how a call was encoded
  and how the output was read differed. What differs is the weights on disk. **What to DO:** one
  `AddOnnxProvider(dir)` per model directory, with `o.Produces = ProviderKinds.Score` on the reranking one
  and its own `o.Id` — the worked registration lives in `.claude/knowledge/extending-lyntai.md` §A provider
  is the ENGINE and stays pure, where it is compiled by `check-samples` and stays runnable after this entry
  becomes history.
  <br>**`OnnxProviderOptions.Produces` is the same field, doing the same job, as `HttpModelOptions.Produces`
  one package over** — it decides how a call is encoded, which graph output is read, and which methods the
  provider answers. A kind it does not serve is refused at composition, naming the two it does.
  <br>**The model is EF Core's provider**: the core is provider-agnostic, a provider is a package with one
  `Add<Backend>Provider(…)` named for the backend, and provider-specific knobs live in that call's options
  action. EF has no `UseSqlServerForReads()`, and there is no `Add<Kind>Provider` here either.

- **`MemoryReview.Grade` is `ReviewGrade`**, on `MemoryReview`, `MemoryReviewWrite` and `MemoryReviewRow`.
  The qualifier distinguishes FSRS's review RATING from the entry's own `MemoryGrade`, which the bare word
  did not. **`MemoryReviewWrite` is constructed by every BYO `IMemoryGraphStore`**, so this is a compile
  break on the implementer path rather than only on the consuming one — rename the argument and recompile.

- **`GraphNode` gained a trailing `bool? Matched = true`** — whether the read that produced the node asked
  a relevance question of it at all, so "not asked" is distinguishable from "asked and scored zero". It is
  a RETURN type, so a BYO `IMemoryGraphStore` constructs it: a positional `new GraphNode(…)` still compiles
  and a positional deconstruction does not. The sibling break class is listed for four write-side types
  below; this is the read-side one, omitted until now. **What to DO:** add the slot where you positionally
  deconstruct a `GraphNode`, and recompile a precompiled caller.

- **One namespace for everything about CALLING a backend, and every call shape named for what it
  PRODUCES** (**D154**). Four peer call families sat in three namespaces because that is where each one
  grew up, so the map contradicted the model: `Lyntai.Lifecycle` held the provider seam, the verdicts and <!-- drift-ok: the entry ANNOUNCING the move has to name the namespace it retired -->
  the vector/score shapes; `Lyntai.Llm` held the text shapes and the front door; `Lyntai.Generation` held <!-- drift-ok: the entry ANNOUNCING the move has to name the namespace it retired -->
  the media ones. They are peers, so they share one home — `Lyntai.Inference`.
  <br>**Moved, namespace only:** `Lyntai.Lifecycle` → `Lyntai.Inference`. No type changed; a consumer edits <!-- drift-ok: the entry ANNOUNCING the move has to name both sides -->
  the `using` and nothing else.
  <br>**Renamed and moved, text:** `LlmRequest`→`TextRequest`, `LlmReply`→`TextResponse`, <!-- drift-ok: the entry ANNOUNCING the rename has to name both sides -->
  `LlmChunk`→`TextChunk`, `LlmChunkKind`→`TextChunkKind`, `LlmUsage`→`TextUsage`, <!-- drift-ok: the entry ANNOUNCING the rename has to name both sides -->
  `LlmMessage`→`TextMessage`, `LlmAttachment`→`TextAttachment`, `LlmReasoning`→`TextReasoning`, <!-- drift-ok: the entry ANNOUNCING the rename has to name both sides -->
  `LlmTool`→`TextTool`, `LlmToolCall`→`TextToolCall`. `LlmConsumers` became **`ProviderConsumers`**, not <!-- drift-ok: the entry ANNOUNCING the rename has to name both sides -->
  `TextConsumers`: the media tools read it too, so it is cross-domain vocabulary that merely grew up on the
  text side.
  <br>**Renamed and moved, media:** `GenerationRequest`→`MediaRequest`, `GenerationResult`→**`MediaResponse`**, <!-- drift-ok: the entry ANNOUNCING the rename has to name both sides -->
  `GenerationChunk`→`MediaChunk`, `GenerationUsage`→`MediaUsage`, `GenerationArtifact`→`MediaArtifact`, <!-- drift-ok: the entry ANNOUNCING the rename has to name both sides -->
  `GenerationInput`→`MediaInput`, `GenerationInputRoles`→`MediaInputRoles`. `MediaResponse` also closes the <!-- drift-ok: the entry ANNOUNCING the rename has to name both sides -->
  last disagreement with the `*Request`/`*Response` naming rule — both come back from a CALL, not from a
  tracked operation, so `*Result` was the wrong spelling of the pair.
  <br>**Unchanged, and deliberately:** the media DOMAIN keeps the word — `MediaRouter`,
  `GenerationPipeline`, `GenerationStage`, `GenerationRenderJob`, `IMediaJobProvider` and the media
  tools are machinery for running a generation rather than the shape of the call. So are the telemetry
  names: `LyntaiDiagnostics.GenerationActivitySourceName` is still `"Lyntai.Generation"` and the metrics
  are still `lyntai.generation.*`, because a consumer subscribes to those by string.
  <br>**Renamed and moved, the FRONT DOOR — the library's primary consumer type:** `ILlmClient`→`ITextClient`, <!-- drift-ok: the entry ANNOUNCING the rename has to name both sides -->
  `LlmClient`→`TextClient`, `ILlmRouter`→`ITextRouter`, `LlmRouter`→`TextRouter`, with <!-- drift-ok: the entry ANNOUNCING the rename has to name both sides -->
  `ILlmClientFactory`/`LlmClientFactory`, `ILlmRouterFactory`/`LlmRouterFactory`, `LlmClientBuilder`, <!-- drift-ok: the entry ANNOUNCING the rename has to name both sides -->
  `LlmClientRegistration`, `LlmStructuredExtensions`, the registration `AddLlmClient`→`AddTextClient`, and <!-- drift-ok: the entry ANNOUNCING the rename has to name both sides -->
  the six decorators — `Delegating`, `RefusalScreening`, `Caching`, `Budgeted`, `RateLimited` and
  `Guarded` — whose `LlmClient` suffix becomes `TextClient`. <!-- drift-ok: the entry ANNOUNCING the rename has to name both sides -->
  <br>**`Lyntai.Llm` is GONE**, with its whole family: `.Routing` folds into `Lyntai.Inference` itself <!-- drift-ok: the entry ANNOUNCING the move has to name the namespace it retired -->
  (`RoutingPolicy` and `DeadHostTracker` were already there), while `.Caching`, `.Budgeting`,
  `.RateLimiting` and `.Cli` keep their shape as `Lyntai.Inference.*`. Those four move because their
  decorators wrap the text front door BY DEFINITION — not because caching or budgeting is text-specific.
  <br>**`Llm` is NOT retired as a word, and this is the line a consumer needs**: it stays on everything that
  ASKS a language model — `LlmScorerBase`, `LlmPairwiseComparer`, `LlmMemoryVerificationPolicy`,
  `LlmMemoryAnnotationPolicy`, and `IScorer.IsLlm`, whose stored form is the `is_llm` column. No schema
  changed and nothing a scorer implements moved.
  <br>**Renamed and moved, the MEDIA ROUTER:** `IGenerationRouter`→`IMediaRouter`, <!-- drift-ok: the entry ANNOUNCING the rename has to name both sides -->
  `GenerationRouter`→`MediaRouter`, with `IGenerationRouterFactory`/`GenerationRouterFactory`, <!-- drift-ok: the entry ANNOUNCING the rename has to name both sides -->
  `BudgetedGenerationRouter`, `RateLimitedGenerationRouter`, `GenerationRoutingPolicy`, <!-- drift-ok: the entry ANNOUNCING the rename has to name both sides -->
  `GenerationSubmission`, `IGenerationJobProvider`→`IMediaJobProvider`, and `GenerationOptions`→ <!-- drift-ok: the entry ANNOUNCING the rename has to name both sides -->
  `MediaOptions` with the four registrations that configure the router — `AddGenerationUsageBudget`, <!-- drift-ok: the entry ANNOUNCING the rename has to name both sides -->
  `AddGenerationRateLimit`, `ConfigureGenerationRouting` and `UseDefaultGenerationCandidates` become <!-- drift-ok: the entry ANNOUNCING the rename has to name both sides -->
  `AddMediaUsageBudget`, `AddMediaRateLimit`, `ConfigureMediaRouting` and `UseDefaultMediaCandidates`.
  `Lyntai.Generation.Routing` is gone; `TextRouter` and `MediaRouter` are finally neighbours, which is what <!-- drift-ok: the entry ANNOUNCING the move has to name the namespace it retired -->
  D153 refusing to MERGE them always implied.
  <br>**`AddGenerationProvider` is DELETED rather than renamed** (**D156**). `AddMediaProvider` would have <!-- drift-ok: the entry ANNOUNCING the removal has to name what it removes -->
  shipped the shape **D152** retired `AddEmbeddingProvider` for — a registration named for what a provider <!-- drift-ok: the entry explains why it did NOT repeat a retired name -->
  produces, when a domain is not a kind of provider at all. It also did two jobs: registering a backend, and
  wiring the media router. Both halves now have true names — **`AddProvider(factory, declares)`** is the one
  door every backend comes through, and **`AddMediaRouting()`** wires the router.
  <br>**The five vendor presets are unchanged**: `AddOpenAiImageProvider`, `AddAutomatic1111Provider`,
  `AddComfyUiProvider`, `AddFalProvider` and `AddLocalDiffusionProvider` do both for you, and each names an
  ENGINE — which is the rule, and was the evidence. A BYO render backend is now two calls instead of one.
  <br>**What KEEPS the word, on the media side:** `GenerationPipeline`, `GenerationStage`,
  `GenerationRenderJob`, `IGenerationArtifactSink` and the media tools — they RUN a generation rather than
  being the shape of a call — plus the tools' wire names (`generate`, `generate_submit`, `generate_status`,
  `generate_fetch`) and the `lyntai.generation.*` telemetry.
  <br>**One doc-comment correction ships with it:** `ProviderVerdict`'s summary named `LlmRoutingPolicy` as <!-- drift-ok: the correction has to name the type it corrects -->
  the text action table. No such type exists — `RoutingPolicy` is the SHARED default every router starts
  from, and `MediaRoutingPolicy` is the media domain's override.
  <br>**Finally, `Lyntai.Providers` means ADAPTERS and nothing else.** Four shared helpers that sat in the
  bare root moved to `Lyntai.Providers.Basic`, so that family is one segment per adapter. All four are
  internal — **no public surface changed**, and nothing a consumer imports moves.


- **The Microsoft.Extensions.AI bridge is removed** (**D146**). `AddExtensionsAiProvider`, <!-- drift-ok: the entry ANNOUNCING these retirements has to name them -->
  `ExtensionsAiProvider`, `AsChatClient()` and `LlmVerdictException` are gone. No provider used it — 0 of <!-- drift-ok: the entry ANNOUNCING these retirements has to name them -->
  43 files across the four real backends — and `AddHttpProvider` already reaches anything OpenAI-compatible,
  which is most vendors. **`Lyntai.Providers.Basic` now needs nothing beyond `Lyntai.Core` and the BCL**,
  dropping a 654 KB dependency every consumer of it carried. If you bridge a vendor that is not
  OpenAI-compatible, say so — the trigger and the plan (its own opt-in package) are recorded in D146, and
  the code is in git history.


- **The Microsoft.Extensions.AI module is a bridge, not a provider** (**D145**).
  `Lyntai.Providers.ExtensionsAi` becomes `Lyntai.ExtensionsAi`, and **`AsChatClient()` moves to <!-- drift-ok: the entry ANNOUNCING this retirement has to name it -->
  `Lyntai.Inference`** beside the `ITextClient` it extends — so consuming Lyntai as an `IChatClient` no longer
  needs an import from a providers namespace. Three of the module's four types never were providers: the
  reverse bridge and the tool-declaration adapter do not implement `IModelProvider` at all. The code stays
  in `Lyntai.Providers.Basic`; only the namespace moves.


- **`Lyntai.Providers.Default` is renamed `Lyntai.Providers.Basic`** (**D144**). "Default" named a position <!-- drift-ok: the entry ANNOUNCING this retirement has to name it -->
  in a list rather than a property of the contents; `Basic` states the membership rule D25 already used —
  the backends needing nothing beyond Core and the BCL. **Namespaces are unchanged**, so a consumer edits
  one package reference and no `using`. Each backend's `Add*` extension also moves into that backend's
  folder, so a provider module is self-contained; only genuinely shared CLI helpers remain at the package
  root.


- **`Lyntai.Tools.Mcp.Hosting` is folded into `Lyntai.Tools.Mcp`** (**D142**). Both referenced exactly <!-- drift-ok: the entry ANNOUNCING this retirement has to name it -->
  `Lyntai.Core` + `ModelContextProtocol.Core` and both shipped in the bundle, so the boundary isolated
  nothing — D123's fold test, applied where it had stopped being asked. **Namespaces are unchanged**:
  `Lyntai.Tools.Mcp.Hosting` remains the namespace of `McpToolHost` and friends, so a consumer edits one
  package reference and no `using`. The retired id is registered for unlisting.


- **The routing ACTION and the media KINDS join the taxonomy they duplicated** (**D140**).
  `GenerationFallbackAction` becomes `Lyntai.Inference.FallbackAction` — the same four members it always <!-- drift-ok: the entry ANNOUNCING these retirements has to name them -->
  had — and `GenerationKinds.Image/Video/Audio/Model3d` become `ProviderKinds.*`, which declared the same <!-- drift-ok: the entry ANNOUNCING these retirements has to name them -->
  names with the same values. D136 merged the routing table's key and left its value duplicated; this is
  that, one layer out. **The LLM-side type moved too** — `Lyntai.Llm.Routing.FallbackAction` is now <!-- drift-ok: the entry ANNOUNCING the move has to name where the type came from -->
  `Lyntai.Inference.FallbackAction`, the same type under one name; a consumer who configured routing by
  `FallbackAction` edits the `using` even though nothing on the generation side told them to. **The two routing POLICIES are untouched** — they differ on `Unsupported` and on
  their unmapped defaults, and that is table content rather than vocabulary. `MediaInputRoles`
  (`init`/`first-frame`/`reference`/`voice`) is NOT merged: those say what an input IS to a generation, not
  what a backend produces.


- **The cross-encoder verification policy moves to `Lyntai.Core` and its transport becomes a provider**
  (**D139**). `AddMemoryCrossEncoderVerification(o => { o.BaseUrl = …; o.EndorseCount = … })` becomes <!-- drift-ok: the entry ANNOUNCING this retirement has to name it -->
  `AddHttpProvider` for the endpoint plus `AddMemoryScoringVerification(o => o.EndorseCount = …)` for what
  memory does with the scores; `CrossEncoderVerificationPolicy`/`Options` become <!-- drift-ok: the entry ANNOUNCING this retirement has to name it -->
  `ScoringVerificationPolicy`/`ScoringVerificationOptions`. A memory policy no longer ships inside a
  provider adapter, and any backend producing `ProviderKinds.Score` fills the seam.
  <br>**One behaviour tightened:** a rerank answer carrying an index the caller never sent, or leaving a
  document unscored, is now rejected whole rather than partially trusted — an unscored slot reads as `0.0`,
  which ranks as confidently as a real score.

- **The provider TYPES catch up with their registrations** (**D138**). `LocalProvider` → <!-- drift-ok: the entry ANNOUNCING these retirements has to name them -->
  `LlamaSharpProvider`, `LocalModelOptions` → `LlamaSharpOptions`, and the namespace <!-- drift-ok: the entry ANNOUNCING these retirements has to name them -->
  `Lyntai.Providers.Local` → `Lyntai.Providers.LlamaSharp` so it agrees with the package again; <!-- drift-ok: the entry ANNOUNCING these retirements has to name them -->
  `OnnxEmbedder` / `OnnxEmbedderOptions` → `OnnxProvider` / `OnnxProviderOptions`. D132 renamed the <!-- drift-ok: the entry ANNOUNCING these retirements has to name them -->
  registrations and left these behind. `LocalDiffusionProvider` keeps its name — there "Local" describes a
  host-supplied binary rather than standing in for a vendor.

- **One verdict taxonomy for every domain** (**D136**). `LlmVerdict` and `GenerationVerdict` become <!-- drift-ok: the entry ANNOUNCING these retirements has to name them -->
  `Lyntai.Inference.ProviderVerdict`; `LlmVerdictClassifier` and `GenerationVerdictClassifier` become <!-- drift-ok: the entry ANNOUNCING these retirements has to name them -->
  `ProviderVerdictClassifier`, and the 101-line translation layer between the two enums is deleted.
  `LlmVerdictExtensions` becomes `ProviderVerdictExtensions` and gains `IsBlameless()`, which both routers <!-- drift-ok: the entry ANNOUNCING these retirements has to name them -->
  now share. **What a verdict MEANS is shared; what a router DOES about it is still per-domain policy** —
  the two action tables and the last-vs-first failure rule are untouched.
  <br>**One visible behaviour change:** a media backend reporting an oversized prompt now yields
  `ContextWindowExceeded` rather than a translated `Unsupported`, and it is substantive rather than
  blameless. It still advances without a dead-host penalty, now via an explicit policy entry.

- **The HTTP backend is named for the transport, not for OpenAI** (**D135**). `AddOpenAiCompatible` → <!-- drift-ok: the entry ANNOUNCING this retirement has to name it -->
  `AddHttpProvider`, `OpenAiCompatibleProvider` → `HttpModelProvider`, `OpenAiCompatibleOptions` → <!-- drift-ok: the entry ANNOUNCING this retirement has to name it -->
  `HttpModelOptions`, in the new <!-- drift-ok: the entry ANNOUNCING this retirement has to name it -->
  `Lyntai.Providers.Http` namespace; `OpenAiFlavor` and its `Flavor` property are deleted outright — the <!-- drift-ok: the entry ANNOUNCING this retirement has to name it -->
  same release then made each wire a PROVIDER rather than a per-registration selector (**D160**, the entry
  above). The old name was false for Ollama's native wire, which posts
  `/api/chat` and `/api/embed` — endpoints that vendor documents as distinct from its OpenAI-compatible
  `/v1` surface. `OpenAiPayload` keeps the name: it denotes OpenAI's
  actual schema. Like every builder method it names what it
  REGISTERS, with the vendor as the qualifier (**D137**).

- **There is one `Add*` per backend, and no route sub-objects** (**D132**, **D133**).
  `AddOpenAiCompatibleEmbedder` is removed and `HttpModelOptions` is flat — <!-- drift-ok: the entry ANNOUNCING these retirements has to name them -->
  `BaseUrl`, `ApiKey`, `Model`, `Produces`, `AzureConventions`, plus the route-specific knobs. `DefaultModel` is
  renamed `Model` and the presets' `defaultModel:` parameter `model:`. `HttpEmbedder` and <!-- drift-ok: the entry ANNOUNCING these retirements has to name them -->
  `OpenAiCompatibleEmbedderOptions` are gone; the wire shape is the internal <!-- drift-ok: the entry ANNOUNCING these retirements has to name them -->
  `HttpVectorTransport`.

- **The `*Embedder` suffix is retired from every registration** (**D132**): `AddOnnxEmbedder` → <!-- drift-ok: the entry ANNOUNCING these retirements has to name them -->
  `AddOnnxProvider`, `AddStaticEmbedder` → `AddModel2VecProvider` (with `StaticEmbedder` → <!-- drift-ok: the entry ANNOUNCING these retirements has to name them -->
  `Model2VecProvider`, naming the export it loads rather than the technique), and `AddLocalProvider` → <!-- drift-ok: the entry ANNOUNCING these retirements has to name them -->
  `AddLlamaSharpProvider`. Every one of them returns an `IModelProvider`; what it produces is a field to
  read, not a suffix to guess.

- **Embedding is an output KIND, not an operation: `ProviderCapabilities.Kinds` becomes `Accepts` + <!-- link-ok: names the member this entry RETIRES -->
  `Produces`** (**D130**). `ProviderOperation.Embed` is removed and the enum is back to the delivery axis
  (`Complete` / `Stream` / `Job`). A backend now declares what it takes in and what it puts out: a chat
  model is `text → text`, a renderer `text → image`, an embedder `text → vector`
  (`ProviderKinds.Vector`). **`Produces` is a list**, so one backend can declare several kinds when a single
  CALL returns them — a multimodal model emitting text and an image — which the previous shape could not
  express at all. Two endpoints behind one hostname is not that: see **D133**. `Supports(...)` becomes `Supports(produces, operation, accepts:, model:, hasInputs:)`, and the
  `Kinds` property on `ComfyUiOptions` / `FalQueueOptions` is renamed `Produces`.

- **Embedding is a CAPABILITY, not a seam: the embedder interface is removed** (**D129**, **D151**).
  Registering two embedding endpoints now gives FAILOVER instead of the second silently replacing the
  first — which is what the HTTP vector transport's own doc admitted: *"there is one embedder slot, so a
  later registration wins"*. That routing is kept; what is gone is the consumer-facing type that wrapped
  it. **`IEmbedder`, its extension helpers and all three `AddEmbeddings` overloads are deleted**, along
  with the `AddSemanticMemory` overloads that took one. `SemanticMemory`, `SemanticSeedSource`,
  `VectorToolSelector` and `GraphMemoryEngine` take `IEnumerable<IModelProvider>` and route over
  whichever declare `ProviderKinds.Vector` — the same shape `ScoringVerificationPolicy` already had for
  `ProviderKinds.Score`, which is the asymmetry D151 removes.
  <br>**What to type instead.** A shipped backend: `AddModel2VecProvider(dir)`, `AddOnnxProvider(dir)`, or
  `AddHttpProvider` / `AddOllamaProvider` with `Produces = ProviderKinds.Vector`. Your own:
  `AddProvider(_ => backend, declares)`, where the backend is an `IModelProvider` declaring it produces
  vectors — three members, exactly what a bring-your-own SCORER already implements. The per-call role
  distinction survives on `EmbedAsync`'s role-aware overload, so an asymmetric model is unaffected.

- **Reranking is routed too: `IModelProvider.ScoreAsync` is removed** (**D153**). A reranker implements
  `IScoreProvider` — `CallAsync(ScoreRequest) → ScoreResponse` — with the verdict beside the scores, for the
  reason the vector side has it: there is no score meaning "I could not", and a zero ranks as confidently as
  any other number.
  | was | now |
  | --- | --- |
  | `IModelProvider.ScoreAsync(query, docs, ct)` | `IScoreProvider.CallAsync(new ScoreRequest(query, docs), ct)` | <!-- drift-ok: the entry ANNOUNCING the removal has to name it -->
  <br>**Scoring verification now FALLS OVER**, which it never did: it took the first capable backend and
  stopped, so a second registered reranker was decoration and a rate-limited one was asked again on the very
  next recall. It stays fail-open — a non-Ok verdict is still `NoOpinion` — and deliberately passes the
  router no logger, because a fail-open seam running on every recall must not turn a transport blip into
  per-recall warnings.
  <br>A backend declaring `Score` without implementing `IScoreProvider` is refused at composition, by the
  same guard as the vector half. That replaces a per-recall warning with a single startup error.

- **Embedding is a ROUTED call with a verdict: `IModelProvider.EmbedAsync` is removed** (**D153**). A vector
  backend now implements `IVectorProvider` — `CallAsync(VectorRequest) → VectorResponse` — and the verdict
  sits beside the vectors instead of failure arriving as an exception.
  | was | now |
  | --- | --- |
  | `IModelProvider.EmbedAsync(texts, ct)` | `IVectorProvider.CallAsync(new VectorRequest(texts), ct)` | <!-- drift-ok: the entry ANNOUNCING the removal has to name it -->
  | `EmbedAsync(texts, role, ct)` | `CallAsync(new VectorRequest(texts, role), ct)` | <!-- drift-ok: as above -->
  <br>**What it buys, and it is not tidiness.** An embed call failing over HTTP used to throw, so the
  embedding path had no verdict to act on: a 429 was retried on the very next recall as if nothing had
  happened. Now a 429 is `RateLimited` and the router cools that host; a 401 answered to a call carrying no
  key is `NotConfigured` and advances blamelessly, where one carrying a key is `AuthFailed` and benches it —
  the same two-term promotion the chat path has had since D31. Vector backends also gain retry-then-advance
  and the blameless-verdict split.
  <br>**A backend that DECLARES `Vector` without implementing `IVectorProvider` is now refused at
  composition**, naming both sides. That mismatch is otherwise silent and total: routing selects on the type
  test while `AddSemanticMemory` reads the declaration, so the backend satisfies startup and is never
  called. It cost the shipped sample exactly that during this change, which is why the guard exists.

- **The cross-domain routing types leave `Lyntai.Inference`** (**D153**). `RoutingPolicy`,
  `DeadHostTracker` and `CooldownScope` move to `Lyntai.Inference`; edit the `using`, the types are
  unchanged. They were never LLM-specific — the generation router and its factory use all three — and
  `Lyntai.Inference` was importing the LLM namespace to reach them, which put the neutral taxonomy
  downstream of one domain. That is the inversion **D140** removed one layer up. `TextRouter`, `TextClient`
  and `ITextRouterFactory` stay where they are; those genuinely are the LLM front door.

- **`QueuedOperation` and `QueuedOperationStatus` moved `Lyntai.Generation` → `Lyntai.Inference`** <!-- drift-ok: the entry ANNOUNCING the move has to name both sides -->
  (**D153**). A queue any kind can serve cannot live in the generation namespace. **What to DO:** edit the
  `using`; the types are unchanged.
  <br>The same change introduced the generic provider seams — `IProviderOutcome` (`Verdict` + `Detail`, what
  routing needs from any response and the whole of it) and `IProviderCall<TRequest,TResponse>` — which are
  additive and live under **Added** with the router that consumes them. `TextResponse` and `MediaResponse`
  declare `IProviderOutcome`; both already had the members, so nothing about either type changes. Two sibling
  seams D153 sketched beside them (a generic stream, a generic queue) were deleted before this release:
  nothing implemented or consumed either, and a public type with no consumer does not earn its keep (D155).

- **The queued delivery mode stops borrowing the word `Job`** (**D153**). `Lyntai.Jobs` is the durable job
  queue an *application* runs — `IJobStore`, `IJobQueue`, `IJobHandler`, `IJobRunner`, `IJobScheduler` — and
  a backend delivery mode is a different thing that composes with it. So:
  | was | now |
  | --- | --- |
  | `ProviderOperation.Job` | `ProviderOperation.Queued` | <!-- drift-ok: the entry ANNOUNCING the retirement has to name it -->
  | `GenerationOperation` | `QueuedOperation` | <!-- drift-ok: as above -->
  | `GenerationOperationStatus` | `QueuedOperationStatus` | <!-- drift-ok: as above -->
  <br>**One agent-visible change**: the generation tools serialize the delivery mode from the enum name, so
  a model reading a backend listing now sees `"delivery": ["queued"]` where it saw `["job"]`. Nothing in
  `Lyntai.Jobs` moves.

- **A PROVIDER is named for its backend; the OPERATION keeps its usual verb** (**D152**). D151 removed the
  embedder *interface* and left the word on a registration, a selector and a namespace — so the taxonomy it
  deleted was still legible on the surface. **Three renames, all mechanical:**
  | was | now |
  | --- | --- |
  | `builder.AddEmbeddingProvider(factory)` | `builder.AddProvider(factory, declares)` | <!-- drift-ok: the migration table ANNOUNCING these retirements has to name them -->
  | `EmbeddingToolSelector` / `AddEmbeddingToolSelector` | `VectorToolSelector` / `AddVectorToolSelector` | <!-- drift-ok: as above -->
  | `Lyntai.Embeddings.Model2Vec` (namespace) | `Lyntai.Providers.Model2Vec` | <!-- drift-ok: as above -->
  <br>**`IModelProvider.EmbedAsync` and `EmbeddingRole` are UNCHANGED**, deliberately. They name the
  operation, which is where every vendor puts the word — OpenAI's `/v1/embeddings` returning
  `data[].embedding`, Ollama's `/api/embed` — and where this seam's sibling methods already take a verb
  (`CompleteAsync`, `GenerateAsync`, `ScoreAsync`). Nothing to migrate.
  <br>**`AddProvider` gains an optional second argument** rather than gaining a sibling:
  `AddProvider(factory, declares: ProviderCapabilities?)` on both overloads. A factory cannot be inspected
  before it runs, and `AddSemanticMemory` must decide at composition time — so a factory producing
  `Vector` states it there. **Existing `AddProvider` calls compile unchanged**; a factory that declares
  nothing is treated as not embedding, exactly as before, and `AddSemanticMemory` fails at startup naming
  the argument to add.
  <br>**What does NOT change, deliberately:** the `/embeddings` and `/api/embed` routes, the `"embedding"`
  JSON field, and `Model2VecProvider`'s own name — `model2vec` is an upstream FORMAT, as ONNX is, and a
  backend is named for what it reads.

- **An embedder is a PROVIDER: `IEmbeddingProvider` is removed** (**D128**). `Model2VecProvider` and
  `OnnxProvider` are `IModelProvider`s declaring `Kinds: ["text"], Operations: [Embed]`, and
  `AddModel2VecProvider` / `AddOnnxProvider` register them into the provider collection. Nothing moves for a
  deployment with exactly one embedding backend; what changes is that a second one is expressible and
  distinguishable by id. (This entry originally kept a minimal bring-your-own interface beside the provider
  seam; **D151** removed it — see the entry above for what replaces it.)

- **ONE provider interface: `Lyntai.Inference.IModelProvider`** (**D127**). It replaces `ILlmProvider`, <!-- drift-ok: the entry announcing a removal has to name what it removed -->
  `IGenerationProvider`, `IGenerationStreamProvider` and `IProviderProbe`. <!-- drift-ok: the removal entry names what it removed --> A backend declares exactly TWO
  members, `Id` and `Capabilities`, and overrides only the operations it serves — `CompleteAsync`,
  `StreamAsync` and `GenerateAsync` have default bodies reporting `Unsupported`, while `IsAvailable` and
  `ProbeAsync` default to reporting the backend usable. A router filters on the declaration before
  dispatching, so an unserved operation is never called. **Migration** is the interface name, a
  `using Lyntai.Inference;`, and adding a `Capabilities` property; the tool-call flags move from ad-hoc
  properties into `ProviderCapabilities.SupportsToolCalls` / `.SupportsStreamingToolCalls`.
  (This entry originally counted `IsAvailable` among the declared members and listed `EmbedAsync` among the
  defaulted operations; the former carried a default body from this change onwards, and **D153** moved
  embedding to `IVectorProvider` — see the entry above.)
  <br>**Named `IModelProvider` rather than `IProvider`** because the bare word collides with
  `IServiceProvider` and every DI sense of "provider", while these are specifically model backends.
  <br>**`IMediaJobProvider` SURVIVES** — submit/poll/fetch/cancel is a stateful protocol keyed on a
  handle, which is a contract shape rather than a content type, and the whole point of this change is that
  content type belongs in data. `GenerationProbeResult` merges into `ProviderProbeResult`, which the LLM <!-- drift-ok: the entry ANNOUNCING the rename has to name it -->
  domain had been duplicating in a different field order.
  <br>**The survivor took GENERATION's order, and a positional caller must be edited:**
  `(Available, Version, Model, Detail)` is now **`(bool Available, string? Detail, string? Version,
  string? Model)`**. Every member is a `string?` except the first, so a call written for the old order
  still COMPILES and files your version string into `Detail` — a silent data defect on upgrade rather than
  a build failure. Use named arguments, or check every `new ProviderProbeResult(…)` with more than one.

- **`GenerationCapabilities` and `GenerationDelivery` are replaced by `Lyntai.Inference.ProviderCapabilities` <!-- drift-ok: the entry announcing a rename has to name what it renamed -->
  and `ProviderOperation`** (**D126**). Capability is DATA in every domain now, not just in generation: a
  backend declares which content `Kinds` it serves, which `Operations`, and which `Models`, and a router
  asks before spending anything. **Two renames inside it are not cosmetic** — `Deliveries` became
  `Operations` because the list must now hold `Embed`, which is a different ask rather than a third way of
  delivering the same one; and `Inline` became `Complete` because a chat completion and an inline image
  render are the same operation over different `Kinds`. `GenerationProbeResult` is unmoved. Migration is <!-- drift-ok: the entry ANNOUNCING the rename has to name it -->
  the type names plus `using Lyntai.Inference;`, and `Supports(request, delivery)` becomes
  `Supports(kind, operation, model, hasInputs)` — the request-shaped overload is gone, because the mapping
  from a domain request to a capability query belongs to the domain's router.

- **`LlmCandidate` and `GenerationCandidate` are replaced by `Lyntai.Inference.ProviderCandidate`** <!-- drift-ok: the entry announcing a rename has to name what it renamed -->
  (**D125**). The two were byte-identical records — `(string ProviderId, string? Model = null)` — one per
  domain, and the generation one's own doc said the pair was the routing unit "exactly as on the LLM side".
  Migration is a type name and a `using Lyntai.Inference;`; the members, the case-insensitive id matching
  and the ordinal model comparison are unchanged. `UseDefaultMediaCandidates` is NOT affected — it is a
  builder method, not the type. **This is the first step of unifying the provider layer**: one candidate,
  then one routing spine, then capabilities declared as data rather than as a type hierarchy.

- **`Lyntai.Providers.ExtensionsAi` folded into the basic provider package** (**D123**) — and then <!-- drift-ok: the entry ANNOUNCING these retirements has to name them -->
  removed outright by **D146**, which found no provider used it. The fold is kept in this list because it
  explains the dependency's route through the release; the bridge itself is gone.

- **`Lyntai.Providers.Local` is renamed `Lyntai.Providers.LlamaSharp`** (**D122**). Every package here is <!-- drift-ok: the entry ANNOUNCING this rename has to name the id it replaces -->
  named for the dependency it ISOLATES, and "Local" stopped naming anything once the in-process static
  embedder landed — it described three things and identified none. **The namespace and every type name are
  unchanged**, deliberately, so the migration is one `PackageReference` and no `using` edit; the
  registration is `AddLlamaSharpProvider(modelPath)`, renamed from `AddLocalProvider` by **D138**. <!-- drift-ok: as above, for the registration -->
  `AddLlamaProvider` next door is a DIFFERENT backend — llama-server over HTTP — and the two must not be
  read as alternatives. The old id is unlisted (**D44**).

- **`ToolLoop`'s constructor gains an optional trailing `IToolSelector? selector` parameter** (**D120**).
  Source-compatible — existing code keeps compiling — but BINARY-breaking for a pre-compiled caller of the
  old signature. Consumers reach the loop through `AddLyntai`, and the constructor already grew this way for
  `logger` and `guards`. An overload was refused deliberately: it would pay for a caller that does not exist.
  **What to DO:** recompile; source is unchanged.


- **`MemoryQuery`'s primary constructor gained an optional parameter**, so a caller compiled against the old
  signature must be RECOMPILED (source-compatible; binary-incompatible). Shipping this in a minor is the
  deferred-SemVer-strictness rule at the top of this file, and an overload preserving the old signature was
  deliberately not added — `repo-mechanics.md` §"Everything before 3.0 is HISTORY" refuses to pay a real
  surface cost for a pre-compiled caller that does not exist.
- **`IExpandableMemory.ExpandAsync` gained a `detail` parameter before its `CancellationToken`.** This is the
  wider of the two breaks: a BYO implementation of that seam must add the parameter to COMPILE, not merely be
  recompiled. It is deliberate — expansion is where the walk discovers, and a caller who asked for whole
  entries on the query was silently getting headlines for everything discovered after the first step. A
  positional caller passing `ct` fourth also breaks, loudly, at compile time.

- **`IMemorySeedSource` — seed retrieval is now a registered, PLURAL collection of retrieval channels, and
  `ReciprocalRankFusionPolicy` fuses the RANKED LISTS they return** instead of one pooled `Relevance` field
  (`docs/DECISIONS.md` **D103**). Three ship: `LexicalSeedSource` (the store's own text read, registered
  unconditionally — the channel every graph engine already had), `SemanticSeedSource`
  (`AddMemorySemanticSeeds`, still NOT registered by default — an embedder registered for its own reasons
  must not silently start steering recall), and `SubjectSeedSource` (`AddMemoryEngine` registers this channel
  unconditionally; `AddMemorySubjectSeeds` only CONFIGURES it, since a subject exists only because an
  annotator was already paid for). `UseGraph(..., seedSources: …)` overrides the set per engine.
  <br>**Within one source, a candidate is ranked by that source's OWN `GraphNode.Relevance` gradient, never by
  list position** — competition-ranked, ties sharing a rank; a node the source did not MATCH earns no rank at
  all, and a source whose matched nodes all carry one value is UNORDERED and earns none either. A candidate
  found by two sources scores the SUM of both reciprocal-rank terms, so agreement between channels is
  rewarded — something a single pooled field could not express. `MemoryCandidate.Ranks` (`MemorySeedRanks`)
  carries the evidence; a candidate carrying no ranks at all — a hand-built engine, a BYO gather — falls back
  to today's pooled-relevance term, byte-identical to before this shipped.
  <br>**Measured on LoCoMo evidence-hit@20** (`docs/archive/memory-measurements-retired.md`): the semantic channel was previously
  unreachable — a real cosine could never outrank a fabricated pooled value — and with per-source fusion its
  `+sem+rel-only` arm now reads **83.0%**, above plain cosine's own **80.5%**, the first mechanical arm to
  clear it. **No default moved** — `SemanticSeedOptions` still ships unregistered.
  <br>**83.0% is a SQLite figure.** Under the shipped default registration (lexical + subject, no semantic)
  against `InMemoryMemoryGraphStore`, no candidate carries a rank, so the whole recall still runs the pooled
  fallback this change replaces — one of three shipped backends is unaffected.


- **`SalienceContext` gains one trailing member**, widening its constructor and its `Deconstruct`. Additive
  for construction by name or position — the default reproduces today's behaviour — and a source break only
  for code that positionally DECONSTRUCTS it.

- **`MemoryItem` and `MemoryVerificationCandidate` each gain one trailing member**, widening their
  constructors and their `Deconstruct`. Additive for anyone constructing them by name or positionally — both
  defaults reproduce today's behaviour exactly — and a **source break only for code that positionally
  DECONSTRUCTS** either record: `var (reference, headline, …) = item` now needs one more slot. The same shape
  `GraphNodeWrite`'s two flags take below.

- **`IMemoryGraphStore.NeighboursAsync` gains a `taskKey` parameter, and `ILinkableMemory.LinkAsync` now
  REFUSES a cross-task link.** A `taskKey` was the isolation boundary of every read except traversal, which
  followed edges wherever they led — so an application that linked across tasks made those entries reachable
  from each other's recalls. A half-boundary is worse than none, because consumers reason about it as a whole
  one. `docs/DECISIONS.md` **D92**.
  <br>**A BYO `IMemoryGraphStore` gets a compile error** naming the member, deliberately: a default body
  would have compiled and silently kept the hole. Pass the `taskKey` through to your node predicate.
  <br>**The capability lost** is asserting an association between facts in DIFFERENT tasks. Keep that in your
  own data — two facts that belong together belong in one task. Traversal is scoped as well as the link
  refused, so an edge an existing database already holds is never walked either.

- **`GraphNodeWrite` gains two trailing flags, `bool GradeStated = true` and `bool HeadlineStated = true`**,
  which widen its constructor and its `Deconstruct`. Additive for anyone constructing it by name or positionally (the default reproduces the old
  behaviour exactly), and a **source break only for code that positionally DECONSTRUCTS the record** —
  `var (engine, task, …) = write` now needs one more slot. A BYO `IMemoryGraphStore` that ignores the new
  member keeps the old grade-overwriting behaviour, which is the bug below; honour it to get the fix.

- **`GraphMemoryOptions.SemanticSeedK`, `.SubjectSeedK` and `.SubjectSeedScan` are REMOVED**, replaced by a <!-- drift-ok link-ok: the entry announcing a removal must name what was removed, and none of the three exists any more -->
  registered `IMemorySeedSource` collection, each source carrying its own options record:
  `SemanticSeedOptions.K` (`AddMemorySemanticSeeds`, NOT registered by default — an embedder registered for
  its own reasons must not silently start steering recall) and `SubjectSeedOptions.K` / `.Scan` (on by
  default — `AddMemoryEngine` registers this channel unconditionally, and `AddMemorySubjectSeeds` only
  configures it, since a subject exists only because an annotator was already paid for). Both new records
  ship the same defaults the removed properties carried, including
  `SubjectSeedOptions.K = 0` as the off-switch. `UseGraph(..., seedSources: …)` overrides the set per engine.

### Added

- **`AddPiperProvider` — streaming text-to-speech, entirely on the host's machine.** A locally-installed
  piper engine behind `IModelProvider`: raw PCM streams through the media stream door as it is
  synthesised (several chunks before one terminal — MEASURED against a real engine, which was GEN6's open
  question), and `GenerateAsync` is the same stream buffered, so the two modes cannot disagree. Chunks are
  typed `audio/pcm;rate=…;bits=16;channels=1;endian=little` with the rate read from the VOICE's own config
  (`audio/L16` is deliberately not claimed — RFC 2586 L16 is big-endian and the engine emits
  little-endian); the terminal's `MediaUsage.Seconds` is derived from the bytes that actually streamed.
  The engine and voice are the host's to provision (D20); the text travels over stdin, never argv; the
  argv is a lookup (`PiperOptions.ArgvFlags`) with `ExtraArgs` for engine-specific knobs, both measured
  against piper 1.8.0.

- **`IProcessRunner.StreamBytesAsync` — a BINARY stream on the process seam** (**D165**), for a child whose
  stdout is data rather than text. Same clocks, kill-on-abandonment and terminal exceptions as
  `StreamLinesAsync` — the shipped runner serves both from one core, so they cannot drift. It is a
  DEFAULTED member: existing BYO runners compile unchanged, and the default REFUSES loudly rather than
  degrading, because binary cannot be served through the buffered member's string-typed stdout — a decode
  is corruption, not a slower answer. **What a BYO runner does:** override it if a byte-streaming backend
  (piper) routes through you; otherwise nothing.

- **The one wallet reaches every kind a router can attribute** (**D163**). A factory-built
  `ProviderRouter<,>` now budgets, rate-limits and records spend for any request it can ATTRIBUTE — checked
  BEFORE the candidate loop, so a refusal costs no backend call and benches no host. Attribution is opt-in
  by shape: implement the new `IConsumerTagged` on a request and expose `ProviderUsage? Usage` on a
  response (a new DEFAULTED `IProviderOutcome` member — existing implementers compile unchanged and report
  null); `VectorRequest`/`ScoreRequest` and their responses already do. Activation is the host's existing
  opt-in — `AddUsageBudget()` / `AddRateLimit()`; a deployment that called neither routes exactly as before.
  <br>**Token caps bind embeds and reranks** (they are token-metered), while renders stay cost-only —
  `BudgetedMediaRouter`'s own rule, now enforced by the one shared budget check all three doors use.
  <br>**The library stamps its own traffic**: memory-seam embeds, semantic recall and scoring verification
  bill to `"memory"`, the tool selector's embeds to `"agent"` — so `Budget.PerConsumer["memory"]` genuinely
  fences memory spend, and a reached cap degrades a recall through the seams' existing fail-open paths.
  A behaviour you may notice after opting in: embedding spend appears in `IUsageTracker` totals under those
  tags, where it was untracked before.
  <br>**`RouterGovernance`** is public for a caller composing a router by hand, and
  **`LyntaiOptions.ResolveTimeout(int? seconds, string? consumer)`** is the text shape's timeout ladder
  over the two facts any shape now carries — both HTTP transports resolve the consumer tier through it.

- **`AddOllamaProvider(id, configure)` — the options door for the Ollama-native provider** (**D160**): an
  embedding registration (`o.Produces = ProviderKinds.Vector`, one batched `/api/embed` call), the context
  window (`o.ContextSize` → `options.num_ctx`), a proxied server's key. The positional preset is unchanged.

- **`ProviderRouter<TRequest,TResponse>` — fallback routing for any call shape** (**D153**). Candidate
  selection, dead-host cooldown, admission and fallback, over whichever registered backends implement
  `IProviderCall<,>`. An application closing it over its own types gets all of it without Core knowing its
  kind exists. `VectorRequest`/`VectorResponse` and `IVectorProvider` are its first call shape —
  `VectorResponse` carries the verdict **beside** the vectors, because there is no vector meaning "I could
  not" and a zero compares as real.
  <br>**It does NOT replace `TextRouter` or `MediaRouter`.** Those differ in eight recorded,
  load-bearing ways — last-versus-first failure, retries present versus absent, one synthetic failure versus
  two — and folding them in would mean eight injection points on the most load-bearing code here.
  Converging them is its own decision.

- **`RunPipelineAsync` — ordered generation stages, each feeding the next.** An extension over
  `IMediaRouter` running `GenerationStage`s in order and chaining each one's artifact into the next
  through `MediaArtifact.ToInput(role)`. Every stage carries its OWN candidates and routes
  independently, because an image backend and a video backend are rarely the same vendor.
  <br>**Nothing was added to `IMediaRouter`** — every stage is an ordinary routed call, which is what
  keeps spend caps, throttling and dead-host cooldown governing a pipeline exactly as they govern one render.
  A test pins that a cost cap reached by stage 1 refuses stage 2.
  <br>**A stage that cannot identify a single artifact to chain REFUSES** (`Unsupported`, without calling a
  backend) rather than guessing. There is deliberately no cleverer default: a media type cannot be branched
  on — a mesh backend reports a GLB as `application/octet-stream` — and "the first `image/*`" picks a UV
  texture atlas, which chains, renders, and is wrong. `GenerationStage.SelectInput` is where a caller who has
  a rule states it, and `InputRole` is theirs too, since the same PNG is a first frame to one backend and an
  init image to another.
  <br>**Nothing is ever re-run**, so a failure at a later stage keeps what earlier stages already paid for:
  `GenerationPipelineResult.Stages` holds every stage that ran, including the one that failed, and
  `FailedAt` says which. Retry WITHIN a stage stays the router's fallback across that stage's candidates.
  Chained inputs are APPENDED to a stage's own `Inputs`, so a style reference the caller attached survives,
  and the caller's `MediaRequest` is never mutated.

- **`WalkAsync` — the n-shot walk, as a surface rather than a loop every consumer writes.** An extension over
  `IMemoryEngine` yielding `IAsyncEnumerable<MemoryWalkStep>`: a recall, then expansions outward from what it
  turned up. **Your `break` is the stop condition**, because how far a walk is worth taking is a property of
  the question rather than a constant — and the sequence is finite whether or not you break, since a step
  that moves nothing ends it and `MemoryWalkOptions.MaxItems` bounds what it may hold.
  <br>**Nothing was added to `IMemoryEngine`, `IExpandableMemory`, `MemoryQuery` or `MemoryItem`** — it
  composes the two seams that already existed, the way `MemoryComposition` composes a recall and a rendering.
  An engine that is not `IExpandableMemory` yields exactly one step rather than failing, and a faulting recall
  still yields step 1 reporting `MemorySources.None`.
  <br>**The merge is the payload.** A step both DISCOVERS entries and UPGRADES held ones from a headline to
  full content, so `MemoryWalkStep` reports both — a count of new entries alone cannot see the upgrade, which
  is the whole point of expanding something you already hold. Identity is the entry's whole `MemoryRef`, so a
  composite's members may each own the same id.
  <br>`MemoryWalkOptions.SeedSelector` replaces the default selection outright, count included; the default
  takes the newly-discovered entries in arrival order, capped at `SeedsPerStep`. It deliberately does not
  order by `MemoryItem.Relevance` — an expanded neighbour carries a relevance from a read that never asked
  one (**D97**).

- **`IMemoryGraphStore.WriteBackAsync` — a recall's whole write-back as ONE store call** (`docs/DECISIONS.md`
  **D101**), with `GraphWriteBack` carrying the touch, the co-activation edges and the review-log rows
  together. **It has a default body** running the three existing members in that order, so a BYO store keeps
  compiling and keeps behaving identically; the SQLite and Postgres stores override it to open one connection
  and read the position totals once. Those three calls previously cost three connection opens and two totals
  reads per recall. **No latency claim is made** — as with `LinkManyAsync` the guarantee is a round-trip
  COUNT: a test counts what the store asks its connection factory for and pins it at one, having read three
  before the override existed. (The totals read is a code fact, not a counted one — nothing observes it.)
  <br>**The review log is written LAST, and that order is contract.** It is the part a caller may lose
  (`RecordReviewsAsync` is best-effort), so writing it after the touch and the edges is what keeps a broken
  log from costing either — previously bought with a second `try/catch` inside the engine, which is now gone.
  An implementation must not reorder it. The one visible consequence: the warning logged when a write-back
  fails no longer claims the recall returned "without learning", which was false whenever a later part was
  the one that failed.

- **`IMemoryGraphStore.LinkManyAsync` — write several edges as one unit of work** (`docs/DECISIONS.md`
  **D99**), with `GraphEdgeWrite` carrying one edge's arguments. **It has a default body** that loops
  `LinkAsync`, so a BYO store keeps compiling and keeps behaving identically; the SQLite and Postgres stores
  override it to open one connection and read the position totals once. A recall links its top hits pairwise
  — ten edges at the shipped `CoActivationCap` — which previously cost ten connection opens and ten totals
  reads. **No latency claim is made**: `memory-scale` cannot resolve the change above its own run-to-run
  noise, so the guarantee is a round-trip COUNT and a test pins it.

- **`GraphMemoryOptions.ExpansionRetrievabilityFloor` — the retrievability a neighbour must still have to be
  walked to** (`docs/DECISIONS.md` **D98**). Default `0`, which admits every neighbour and is what every
  release through 3.0.2 did, so nothing changes unless a deployment asks. `EdgeHalfLife` decays the EDGE and
  nothing consulted the ENTRY on that path, so a recall could bury a superseded fact and an expansion of its
  neighbour handed it straight back. It EXCLUDES from the walk rather than deleting, and never filters the
  entry the caller named — only the walk out from it. Measured on LongMemEval's knowledge-update class: a
  context holding the current value and not the superseded one held flat at 40.0% across three shots instead
  of falling to 36.0%, at a cost of 4 points of current-fact hit rate.

- **`SalienceContext.SimilarCount` — how many stored entries actually resemble a write**, as opposed to
  `ComparableCount`, which is the raw return of a search asking for `SimilarityK + 1` with no floor and
  therefore saturates: it reports the same number for a write resembling one thing and a write resembling
  many. The filtered count separates those, which the raw one structurally cannot.
  <br>Bounded by however many neighbours that search actually returned, so it is a floor on density and never
  a census — read it as "at least this many". Not by `SimilarityK`: the request is `SimilarityK + 1` so that a
  re-remember can lose one to self-exclusion and still see `SimilarityK`, and a fresh write, having nothing to
  exclude, can therefore report `SimilarityK + 1`. `0` when no similarity search ran, exactly as `Novelty`
  already reports that case.

- **`MemoryItem.Metadata` — a recall now returns what the write put in `MemoryWrite.Metadata`.** The write
  side has promised "an engine whose store cannot hold it ignores it" since it shipped and the read side said
  nothing, so metadata was **writable and unreadable**: `GraphNode.Metadata` was persisted, returned by the
  store, and dropped at all three of the places the engine projects it onto `MemoryItem` — one in
  `RecallAsync` and two in `ExpandAsync`, which projects the entry the caller NAMED separately from its
  neighbours. A consumer wanting a kind, a source or its own ordering key back had to keep a second copy
  outside the library.
  <br>Graph and curated engines round-trip it; lexical and semantic return `null`, because `MemoryEntry` and a
  vector hit have nowhere to keep it. **`null` means the engine does not carry metadata, never that the caller
  wrote none** — write a sentinel key if you need those apart. **A recall and an expansion answer alike.**
  Pinned for every engine by `MemoryEngineContract.Metadata_written_is_returned_or_explicitly_absent`, which
  asserts the round trip where it is supported and asserts `null` where it is not, so neither answer can pass
  vacuously — and by `Metadata_survives_an_EXPANSION_not_only_a_recall` for the expansion path the first one
  does not call. `docs/DECISIONS.md` **D93**.

- **`MemoryVerificationCandidate.Relevance` — a verifier is shown the score the caller will see.** A candidate
  carried an id and a headline, so the only route from those to *did anything answer this* is reading the
  text, which means an LLM, and `LlmMemoryVerificationPolicy` was the one shipped implementation. The engine
  had each candidate's score and did not pass it; a policy can now read the distribution too.
  <br>**It is not a model-free ANSWER, and nothing here claims one.** Its scale and shape are source- and
  backend-specific: one request mixes a graph store's normalized rank POSITION, a real cosine on a semantic
  seed, a flat `1` on a graph-walk or subject seed, and `0` for a grade-admitted non-match. Rank position puts
  the best row at exactly `1` whatever the query, so a top score of `1` is not evidence of a good match, and
  no absolute floor can be derived from this number alone — prefer a RELATIVE test, and read it as an ordering
  rather than a fit. **No score-floor policy ships**: the threshold is a property of the deployment's embedder
  and corpus (`generic-library` rule 7). `docs/DECISIONS.md` **D93**.

- **`IProviderRouterFactory` — dead-host cooldown and admission finally reach the vector and score kinds,
  and any kind an application defines** (**D155**). **D153** gave every kind the routing mechanism and left
  the bookkeeping to whatever the call site had, which was nothing: embedding and reranking each built a
  router per call with no tracker and no admission, so a backend that answered 429 was asked again on the
  very next recall while the chat path would have benched it. The factory binds the ONE `DeadHostTracker`,
  the ONE `IProviderAdmission` and the pool's configuration key — so one tenant's exhausted quota no longer
  benches another's on these paths either.
  <br>**Nothing you have written changes.** `SemanticMemory`, `SemanticSeedSource`, `VectorToolSelector`,
  `GraphMemoryEngine` and `ScoringVerificationPolicy` each gain ONE optional trailing parameter, supplied
  automatically by `AddLyntai`; no existing parameter moved, was renamed or changed type, and passing no
  factory still routes exactly as before.
  <br>**For an application-defined kind**, this is the seam that makes D153's promise true: close
  `IProviderCall<TRequest,TResponse>` over your own types, inject `IProviderRouterFactory`, and
  `For<TRequest,TResponse>(providers, synthesize, serves)` returns a router with candidate selection,
  cooldown, admission and fallback — without this library knowing your kind exists.

- **`ScoringVerificationOptions.ProviderId` names WHICH backend verifies a recall** (**D148**). Unset it
  still takes the first registered backend that produces `ProviderKinds.Score`, so nothing moves for a
  deployment with one — but with two, that was registration ORDER deciding what verifies memory, reported
  nowhere. D139 makes a second one likely rather than hypothetical: a cross-encoder registered for a tool
  selector became the memory verifier as a side effect of existing. A name matching no registered backend,
  or one that does not declare `Score`, throws where the policy is composed rather than reporting
  `NoOpinion` on every recall.

- **An OpenAI-compatible backend declares what it `Produces`** (**D130**, **D131**, **D133**). One
  registration is one backend: `o.Produces = ProviderKinds.Vector` posts to `/embeddings` instead of
  `/chat/completions`, declares `Complete` alone (there is no partial embedding), and enters the routed
  `IEmbedder`. A host answering BOTH routes is registered twice, under two ids, so a trace names the
  backend that answered.


- **A reranker is a provider like any other: `ProviderKinds.Score`** (**D139**). `IModelProvider` gains
  `ScoreAsync(query, documents)` — one score per document, in INPUT order — and an HTTP reranker is
  `AddHttpProvider("rerank", o => { o.BaseUrl = …; o.Produces = ProviderKinds.Score; })`. No new
  registration method, no new options type, no new package: `Produces` picks the `/v1/rerank` route exactly
  as it picks `/embeddings`. This is D130's prediction collected, and it makes a cross-encoder reachable by
  anything — a ranking policy, a scorer, a tool selector — rather than by memory alone.

- **`VectorMath.NormalizeInPlace`** (**D141**) — the L2-normalization every embedder backend needs, in the
  one package both can reach. The ONNX and model2vec adapters each carried a copy; a BYO `IEmbedder` that
  normalizes should use this one, for the same reason `VectorMath.Cosine` exists: two backends that
  normalize differently do not rank identically.


- **`AddBridgeProvider(id, complete, stream?, capabilities?)`** (**D147**) — register a backend from a
  FUNCTION. Whatever can already answer (a vendor SDK, an in-house service, a `Microsoft.Extensions.AI`
  `IChatClient`), you write the few lines of mapping you need and routing, fallback, dead-host cooldown,
  admission and the ops layer come along. **It costs no dependency**, which is why it lives in `Lyntai.Core`
  where the ecosystem-specific bridge D146 deleted never could. A bridge declares only the operations it was
  handed a delegate for; pass `capabilities` to declare anything other than text in, text out.


- **In-process RERANKING through the ONNX provider.** A cross-encoder export runs through ONNX Runtime
  beside the embedder — the same `AddOnnxProvider(dir)`, with `o.Produces = ProviderKinds.Score` saying
  which kind the registration serves (**D157**): `[CLS] query [SEP] document [SEP]` in, one
  relevance logit out. **That declaration is the whole of the wiring** —
  `AddMemoryScoringVerification()` selects any backend producing scores (**D139**), so a recall is reranked
  by a local file with no server, no port and no `/v1/rerank` endpoint. A multi-label head is REFUSED rather
  than read at column 0: which label means relevance is the model's own convention, and guessing returns
  well-formed numbers in the wrong order. **No quality figure is claimed** — the shipped assertion is that
  it reproduces a published reference pair, which is a screen rather than a measurement.

- **`WordPieceTokenizer.Encode(a, b, maxTokens)` — a PAIR, which is what a cross-encoder scores.** Emits
  `token_type_ids` 0 across `[CLS] a [SEP]` and 1 across `b [SEP]` — the segment signal telling a query from
  a document, and precisely what llama.cpp's GGUF conversion zeroes. **The truncation budget is spent on
  `b`**, and `a` is shortened only when it cannot fit alone: losing a long document's tail costs some
  evidence, while losing the query's changes the question being asked. The reference implementation
  truncates longest-first; this states the rule a reranker actually wants rather than inheriting one.


- **`LlmPairwiseComparer` answers an IDENTICAL pair itself, and asks no judge.** Two identical outputs
  cost two model calls under the default position-bias mitigation — and could come back WRONG: on identical
  text there is no signal for a judge to overcome its position bias with, so it can answer "a", and the
  two-pass check cannot catch it because both passes see the same two strings. It is now a `Tie`, `Judged`,
  with no call. **Ordinal equality only** — whether trailing whitespace or casing matters is a judgement
  about the caller's domain, so anything short of identical still reaches the model.

- **`JsonExtract.TryReadObject` — CODE repairs the punctuation a model gets wrong, instead of paying a
  second call for it.** `CompleteJsonAsync` extracted the object out of prose and then asked the model to
  try again whenever what it found did not parse STRICTLY — so a trailing comma or a stray `//` comment
  cost a whole repair round trip, which is fail-closed where every other seam is fail-open, spends a second
  usage-budget and rate-limit charge, and never returns a cached hit. Those are punctuation, not missing
  meaning. The read now tolerates them and **re-serializes**, so the standing guarantee that an `Ok` verdict
  means `JsonDocument.Parse(reply.Text)` succeeds is unchanged — an already-strict object is handed back
  byte for byte, and only a repaired one is reformatted.
  <br>**A TRUNCATED object still retries**, deliberately: it is missing content rather than commas, and only
  the model can supply it. And `JsonExtract.IsValid` stays STRICT — `StructureScorer` uses it to GRADE
  whether a model emitted well-formed JSON, so a grader that accepted a trailing comma would score
  malformed output as perfect. One helper, two questions, kept apart.


- **An in-process embedder with NO server, GPU or port** (**D121**, **D122**).
  `AddModel2VecProvider(modelDirectory)` over a `model2vec` lookup table, **in `Lyntai.Providers.Basic`** —
  no new package and **no new dependency**, because its WordPiece tokenizer is owned rather than referenced
  (**D122**: `Microsoft.ML.Tokenizers` cost 812 KB of closure, with `Google.Protobuf`, for one call). Both
  packages keep their `✅` trim/AOT rows. **The case is operational, not quality or speed**:
  encode-only vectors are byte-identical across devices and a local HTTP call already measures 0.4 ms, so
  what this buys is a desktop or game application that cannot spawn a server at all. Priced:
  `potion-base-8M` (30,236,760 B) costs **0.5 points** on the shipped memory default and about 12 on a
  purely embedding-bound selective task — how much an embedder is worth is a property of the ARM. It also
  has **no context limit**, where every sub-100 MB transformer embedder rejects an input past 512 tokens.
  <br>Owning the tokenizer also **corrected four ways the referenced one lost text** — `\t`/`\n`/`\r` did
  not separate words, `$ ^ + = | < >` were dropped though each has a vocabulary row, an unmatchable symbol
  was dropped rather than `[UNK]`, and accents were not stripped though the model's config asks for it.
  Nothing released was affected; the defect arrived and left inside this release (`docs/FIXES.md`).

- **`Lyntai.Providers.Onnx` — an in-process TRANSFORMER embedder** (**D124**). `AddOnnxProvider(dir)` runs
  a sentence-transformer through ONNX Runtime with no server and no port, completing the CPU column of the
  in-process 2×2 whose static half shipped as **D121**. Measured, it is worth roughly **+9.6 points** of
  tool-routing accuracy at three options over the static class at comparable model bytes — for ~16 MB of
  native runtime and this package's trim/AOT claim, and a 512-token limit the static class does not have.
  **It references the MANAGED half of ONNX Runtime only**: add `Microsoft.ML.OnnxRuntime` (CPU),
  `.DirectML` (any DX12 GPU) or `.Gpu` (CUDA) in your app, exactly as `Lyntai.Providers.LlamaSharp` leaves
  the backend choice to you — so the same package also serves the GPU cell. Pooling, normalization and the
  sequence limit are read from the model's own `1_Pooling/config.json`, `modules.json` and `config.json`
  rather than guessed.

- **`IEmbeddingProvider` — embedding backends join the provider family** (**D124**). `IProviderIdentity` +
  `IEmbedder`, so an embedder carries the `Id` and `IsAvailable` that the chat and media provider seams
  already do: a deployment can register more than one and tell them apart, and a
  diagnostic can say WHICH embedder produced a vector. **Additive on purpose** — `IEmbedder` is unchanged,
  because adding a base interface that introduces a required `Id` would break every BYO embedder at
  compile. `Model2VecProvider` and `OnnxProvider` both implement it; `Model2VecProviderOptions` gains `Id`.

- **`Lyntai.Text.WordPieceTokenizer` — a BERT tokenizer the library owns** (**D122**). `FromModelDirectory`
  takes its rules from the model's own `tokenizer_config.json` rather than a caller's guess, because the ids
  a model was built against depend on them. Public because it is general text logic, not the embedder's
  private business: anything wanting a token-aware step — a budget in tokens rather than characters, a
  future ONNX embedder — can use it. `EncodeToIds` emits CONTENT tokens only, with no `[CLS]`/`[SEP]`,
  because a `model2vec` table must not have them; `Encode` is the transformer path, adding those tokens
  plus the attention mask and segment ids a BERT graph takes as separate tensors.

- **`IToolSelector` and `AddVectorToolSelector` — the tool roster can be BOUNDED before the model sees
  it** (**D120**). `IToolRegistry` hands the loop every registered tool on every iteration and the model
  supplies no bound of its own: a 4B invokes a tool on **90-95%** of requests nothing on the roster serves,
  and two preamble rewrites in opposite directions moved that by nothing — so wording is not the lever.
  `VectorToolSelector` is the shipped implementation, model-free, scoring the request against each tool's
  own name and description; measured, that arm still picks the right tool from **35** options **81.5%** of
  the time against 3% chance. **Fail-open in three ways** — no selector, a faulting selector and an empty
  result all leave the roster whole, because dropping the tool a request needed is the failure that matters.
  A `Limit` of zero or less narrows nothing. Unregistered by default; the loop is unchanged without it.

- **A memory seam's `Model` that its client can never honour now FAILS at composition** (**D119**).
  `AddMemoryVerification`/`AddMemoryAnnotation` set `TextRequest.Model`, but the router resolves
  `candidate.Model ?? request.Model` — so on any deployment whose candidates pin models globally the setting
  did nothing, and both seams are fail-open, so the judge ran on another model and nothing reported it.
  Composition now throws when EVERY candidate the seam's client routes over pins a model and none is the one
  asked for. **Narrow on purpose**: a single unpinned candidate makes the request reachable, so a
  partly-pinned list still composes and a deployment that set only one of the two values is untouched. The
  router's precedence is unchanged.

- **`MemoryVerification.Scores` — a verification verdict now carries the score it judged on** (**D118**).
  `ScoringVerificationPolicy` computed a real-valued score per candidate and discarded all of it at the
  endorsement cut; no public type carried a per-option confidence out of a model-backed seam, which is what
  a decision system is usually built on. It covers EVERY candidate scored, not the endorsed subset — the
  rejected scores are the half a margin needs. **Null is not an empty map**: null means the policy reported
  nothing, a map of zeros is a judgement that nothing matched. The scale is the policy's own and is not
  comparable across policies — a real reranker scored a known pair at +1.19 and −10.23, so anything assuming
  `[0,1]` would drop the discriminating half. An `LlmMemoryVerificationPolicy` judge leaves it null.
  Additive; no default moves.

- **`ToolLoopResult.Transport` and the `ToolTransport` enum — a tool loop now reports which transport ran**
  (**D117**). `ToolLoop` prefers native function-calling and silently falls back to its own prompt protocol
  when `ITextClient.SupportsToolCalls` says no. That fallback is not a degradation of degree: measured on one
  model both ways (`docs/memory-measurements.md` §5), it takes false calls from 20-30% to **90-100%**,
  convergence from 99.4-100% down to **11.3-24.4%**, and bills an extra repair round. Until now the choice
  reached an OpenTelemetry span tag and never the caller.
  <br>**A result property rather than a warning**, because reporting which transport ran is a fact about what
  happened rather than a claim about whether it was bad — a warning would have had to ship a roster-size
  threshold picked from one model on a synthetic corpus. **Nullable on purpose**: `None` says no tools were
  registered, `null` says a BYO `IToolLoop` never reported. Additive; no default moves, and the streaming
  door is unchanged.

- **`LyntaiOptions.ToolProtocolPreamble` and `ToolLoop.DefaultProtocolPreamble` — the tool-loop's prompt
  protocol stops being a compile-time constant.** `IToolLoop`'s fallback path sends a system message the
  library authors; until now no deployment could see it or change it, which `docs/model-tasks.md` §2 records
  as a standing limitation. The preamble is now the INSTRUCTION half only — **the tool roster is always
  appended and cannot be suppressed**, because a loop whose model was never told what it may call still runs
  and still answers, from its own knowledge. `DefaultProtocolPreamble` is public so a consumer can append to
  the shipped text rather than retype a contract the loop's own parser depends on.
  <br>**The default is unchanged, deliberately.** Measured 2026-09-12 (`docs/memory-measurements.md` §5,
  `docs/model-tasks.md` §3.1): a 4B given a 3-7 tool roster invokes a tool on **90-95% of requests nothing on
  the roster serves**, and two preamble rewrites in opposite directions moved that by nothing — one reached
  100%, the other was significant in 0 of 10 paired cells. **Prompt wording is not the lever**, so no wording
  earned the default; the option exists so a deployment can try its own and measure it.

- **`ProviderConsumers.Chat` — the tag the library was already emitting now has a constant to cap it with.**
  `ChatTurn.Consumer` defaulted to a bare `"chat"` literal and `IChatOrchestrator` puts it straight onto the
  request, so it reached the usage tracker and the budget layer as a fifth library-emitted tag with nothing
  to key on — the exact hazard `ProviderConsumers`' own remarks describe, *"a bucket no cap covers and no report
  names"*. The value is unchanged, so nothing moves for an existing deployment; what changes is that
  `Budget.PerConsumer[ProviderConsumers.Chat]` and its three siblings now bind something nameable.
  <br>**The four per-consumer maps are how a deployment DECLARES that one workload is latency-critical and
  another is background** — per-workload, which is finer than a per-process profile. `GenerationTools` now
  references `ProviderConsumers.Agent` rather than repeating the literal, and `Agent`'s own docs record what it
  does NOT cover: the tool loop forwards the CALLER's tag, so its iterations bill to whatever the caller
  set. That is deliberate — re-tagging would silently move spend out of a cap someone already configured.

- **`AddMemoryScoringVerification` — fill the memory verification seam with a RERANKER instead of an
  instruct model.** A cross-encoder over any OpenAI/Cohere-shaped `/v1/rerank` endpoint (llama.cpp's
  `--reranking` mode, Cohere, Jina, TEI). It scores `(query, candidate)` pairs and never generates, so it
  runs in a fraction of the memory an instruct model needs and pays none of generation's latency.
  <br>**Why it is worth having:** on LoCoMo a sub-500 MB cross-encoder captured **6.0 of the 7.0 points** a
  perfect judge offers, while the 4B instruct judge *spends* 10.5 at the shipped depth. Until now the only
  code that could call a rerank endpoint was a bench harness, so that measurement described a configuration
  no consumer could actually reach. Both remain ladder rungs rather than defaults —
  `docs/memory-measurements.md` §5 owns the figures and their limits, and this seam still ships empty.
  <br>**Set `ScoringVerificationOptions.EndorseCount` to your recall limit.** It cannot be defaulted
  for you, because `MemoryVerificationRequest` deliberately does not carry the caller's limit. A fixed count
  keeps promotion a REFINEMENT of the ranking; endorsing more than a page replaces it, which is precisely
  how the instruct judge lost its points. Opt-in and fail-open like every model-backed memory seam: an
  unreachable endpoint reports no opinion and leaves the ranking untouched. `docs/model-tasks.md`.

- **`MemoryVerificationCandidate.Content` — a verifier can read the entry, not a truncation of it.** The
  candidate carried a headline, which is `GraphMemoryOptions.HeadlineChars` characters of the content (120
  by default), so a policy that scores WORDING was scoring a fragment. Measured on LoCoMo: a cross-encoder
  reranker given headlines **spent 7.5 points** against the arm it was meant to improve, and given whole
  entries **gained 5.0**, landing 1.5 short of a perfect judge.
  <br>**Nothing changes unless your policy reads it.** The field is additive and costs no extra query — the
  store already selects the column — and the shipped `LlmMemoryVerificationPolicy` still reads the
  headline, because a judge pays by the token and only the policy knows whether it is paying. `null` means
  nobody supplied one, which is distinct from a genuinely empty entry. `docs/DECISIONS.md` **D108**.

- **`AddLlamaProvider` — a preset for llama.cpp's `llama-server`**, beside the existing `AddOllamaProvider`.
  Default base `http://localhost:8080` (llama-server's own port), id `"llama"`, keyless, plain OpenAI schema
  off the server ROOT — llama-server has no native surface to pin, so unlike Ollama it can take an
  attachment carrying only a remote `Uri`.
  <br>**`defaultModel` is a LABEL there, not a selector.** A `llama-server` started with `--model` serves
  exactly one model and answers to whatever `--alias` names it, so a wrong model name is not an error — you
  get the loaded model either way. It selects only on a router server (`--models-dir`). Nothing about
  existing wiring changes; `AddHttpProvider` already reached llama-server and still does.

- **`SqliteRuntime.DisableMemoryStatistics()` — the read-concurrency ceiling, and the one line that lifts
  it.** SQLite collects memory-allocation statistics by default, and maintaining them takes a
  process-global mutex on every allocation and free. Since SQLite allocates heavily inside an FTS5 query,
  concurrent readers serialise on that counter rather than on anything in the database: read-only graph
  recalls PEAKED AT TWO WORKERS on a 22-core machine and fell to 216/s by sixteen. With the statistics off
  the same ladder rises monotonically — **340/s → 4,665/s at eight workers and 216/s → 6,275/s at
  sixteen** — while single-threaded throughput is unchanged, so this buys concurrency rather than speed.
  <br>**Lyntai never calls it and no default moved.** `sqlite3_config` configures the native library the
  whole process shares, and it disables `sqlite3_memory_used`, `sqlite3_status` and the soft and hard heap
  limits for the host's own SQLite too. Call it at startup, before the first connection is opened; it
  returns `false` rather than forcing anything if SQLite has already initialised, because the way to force
  it is undefined behaviour while a connection is live. `docs/memory.md` §7, `docs/DECISIONS.md` **D107**.

- **`GraphMemoryOptions.VerdictCombination` — a verifier's verdict can COMPETE on rank instead of
  partitioning** (`MemoryVerdictCombination.Partition` / `.Fuse`). The partition is the default and is what
  every release has done, so nothing moves for anyone who does not set it.
  <br>**What it is for.** Promotion ahead of the cut is absolute today, so a verdict endorsing more
  candidates than the caller's limit REPLACES the page instead of refining it — everything unendorsed is
  pushed off however well it was ranked. That was the only signal in this engine combined by partition rather
  than by rank competition. Measured on LoCoMo with a real 4B judge at the shipped depth, the partition cost
  **10.5 points** of evidence-hit on one embedder and **12.0** on a second — the harm replicates.
  <br>**It removes MOST of that loss and never beats the base** — insurance, not an improvement. Fusing the
  same verdict recovered all of the loss on the first embedder and 9.5 of 12.0 on the second, so how much it
  recovers is embedder-dependent. The rescue a verdict exists for survives either way: an endorsed candidate
  below the limit still reaches the page, it just no longer displaces a better-ranked one. Reach for it when
  the judge is weak or `VerificationDepth` is deep.
  <br>**The default did not move** because that would be a silent reordering no consumer can detect at
  compile time, bought on one model and one workload. `docs/DECISIONS.md` **D105**.

- **`IMemorySeedSource.Kind` — a retrieval channel can say what it IS, not just what it is called**
  (`MemorySeedKind`: `Lexical` / `Semantic` / `Subject` / `Custom`). The two wiring diagnostics ask the role
  instead of matching a name.
  <br>**It fixes a check that accused correct wiring.** They asked whether a source was NAMED `"semantic"` or
  `"subject"`, so a consumer's own vector channel under any other name produced a finding recommending
  `AddMemorySemanticSeeds()` on wiring that was already right — and under `StrictWiring()` that false finding
  THREW at startup. A rename of a shipped source silently muted the finding instead, the permissive
  direction. Both are gone.
  <br>**Additive and defaulted, so no BYO source breaks**: `Kind` has an interface default of `Custom`, and a
  `Custom` channel makes the diagnostics **abstain** rather than accuse — it may BE the channel they would
  report missing, and the engine cannot tell. Declare a kind to be counted; the cost of not declaring is
  silence, never a false finding. Pinned by a positive control so the diagnostic cannot be switched off
  unnoticed.

- **`MemoryQuery.Detail` — ask a recall for whole entries instead of headlines** (`MemoryDetail.Headline`,
  the default and today's behaviour, or `.Full`). `docs/DECISIONS.md` **D104**.
  <br>**Priced rather than offered.** A recall withholds associative content until an expansion asks for it,
  which is what makes a first load cheap (**D100**) — and on LoCoMo that costs **11.7 token-F1** for the SAME
  twenty items (200 questions), essentially the whole gap to plain cosine. The reader's "the excerpts
  contained none" refusals fall from 29 to 13 on identical turns. `docs/task-archive.md` Part 136.
  <br>**At the full 1,540 questions that leaves the engine LEVEL with plain cosine** — 42.0 against 42.4 at
  the same twenty slots and within 1.2% of the same context, a −0.4 where the 200-question sample read −0.3.
  `docs/task-archive.md` Part 138.
  <br>**Per CALL, not per deployment**, because one application wants both: an index of what is RELATED wants
  headlines, a reader that must ANSWER wants the entry. Reaching this previously took N calls of
  `ExpandAsync(reference, hops: 0)`, one per returned item.
  <br>Only `GraphMemoryEngine` changes — the lexical, semantic and curated engines have no separate short
  form and already returned content either way. Stated as a cross-engine contract fact so a future engine
  inherits it, with the graph engine additionally pinning that the DEFAULT still withholds.
  `MemoryQuery.CharBudget` prices the extra text, so the same budget admits fewer items.

### Fixed

- **`ConfigureRouting` now reaches every kind.** Factory-built routers — vector, score, and any kind an
  application defines — routed on `RoutingPolicy`'s defaults whatever the operator configured: retries, the
  `LYNTAI_RETRY_*` variables and per-verdict overrides applied to chat alone, silently. The factory now
  defaults its policy to `LyntaiOptions.Routing`; an explicit `policy:` argument still wins.

- **A reranker's outage no longer benches the embedder beside it.** Factory-built routers keyed cooldown on
  the bare configuration/id while sharing the ONE tracker, so two `AddOnnxProvider` registrations — both
  defaulting `Id = "onnx"` — shared a bench ACROSS KINDS, and a failing reranker silenced recalls. Keys are
  now namespaced per closed shape (`vector::`, `score::`), the rule `MediaRouter`'s `generation::` prefix
  already applied; two docs that claimed this held everywhere now describe code that does.

- **`AddHttpProvider`'s composition-time declaration silently dropped `Stream`** (and both tool-call flags):
  the declaration restated `Produces` and hand-restated `Operations` as `[Complete]` while the built provider
  declared `[Complete, Stream]`. Nothing read the operations half yet, so no consumer broke; the declaration
  is now derived by the same code the built provider runs, so the two can no longer drift.

- **`MediaResponse.Success(null!)` surfaced as an unnamed `NullReferenceException`** where its vector and
  score twins name the argument; it now throws `ArgumentNullException` like them.

- **Two shipped doc claims corrected**: `ProviderCapabilities`' worked example taught the one-host
  `[text, vector]` declaration D133 retired (a host serving both routes is two registrations under two ids),
  and the scoring-verification registration doc pointed at the cross-encoder registration D157 deleted.

- **Documentation that survived two seam unifications and said things that are no longer true.** The
  `README.md` offered a capability-probe sample whose `provider is not IModelProvider` type test is always
  true (`ProbeAsync` moved onto the base seam in **D127**, so there are three optional capabilities, not
  four), listed streaming generation under an interface that no longer exists, and advertised the
  `Microsoft.Extensions.AI` bridge **D146** deleted — as did `IProviderIdentity`'s and
  `LyntaiDiagnostics`' shipped XML docs. The package count was one too high. Nothing about the library's
  behaviour changed; what a consumer reads about it did. Two new gates (`check-tautology`, and a
  `check-backlog` rule) make the shapes behind those two classes fail rather than ship.

- **…and the rest of it, in the tiers that sweep did not read.** `README.md` still labelled
  `Lyntai.Generation` **Experimental** and justified its package boundary by the release cadence **D70** <!-- drift-ok: the entry ANNOUNCING this retirement has to name the label it removes -->
  withdrew with the carve-out — in a table cell the `retiredTerms` rule could not match, now widened.
  `Lyntai.Providers.Basic`'s package description still called itself "the default set" (**D144** renamed it
  for exactly that reason), and four `*.csproj` comments were a rename behind: the bundle advertising the
  deleted `Microsoft.Extensions.AI` bridge, the `Microsoft.Extensions.AI.Abstractions` justification left
  annotating the reference that outlived it, `Providers.Default`, and a namespace the HTTP family left in
  **D135**. No prose gate reads a `*.csproj`; measured at 0 hits over 18 files, so these were corrected by
  hand rather than by widening one. Detail in `docs/task-archive.md` Part 240.

- **Contract rules that existed only inside the two SQL backends are now on the seams themselves.**
  `IMemoryGraphStore.UpsertAsync` states that the engine advances FIRST and atomically and that only the
  position comes from `GraphNodeWrite.Advance` (the three policy-independent primitives never do, which is
  what makes the age policy swappable); `TouchAsync` states that a touch advances the engine on NO scale, so
  a recall cannot age every other entry; `LinkManyAsync` states that one position snapshot per batch is more
  CORRECT rather than merely faster, which an override must keep. `IJobStore.ListAsync` states that a
  non-positive limit returns empty on every backend and `ReportStepAsync` that the capped step log is a
  read-modify-write an implementation must serialize per JOB; `ITraceStore` states the step-ordinal fallback;
  `MemoryEvictionPolicy.TracksAccess` states that a queried recall is use and a list-all is not. A BYO store
  reads the seam, not somebody else's backend. Detail in `docs/task-archive.md` Part 241, and the
  Governance-guard design in **D150**.

- **A cross-encoder export whose head cannot carry one score per pair is now refused at COMPOSITION.**
  A score-producing ONNX registration pointed at a multi-label (NLI) model used to load cleanly and refuse
  on the first score — into `AddMemoryScoringVerification`, which is fail-open and reported `NoOpinion`, so
  every recall came back silently unverified and looked exactly like having no scoring backend registered.
  The provider now reads the label axis the graph itself declares and throws at load. An
  export that declares a DYNAMIC label axis is unaffected — it states too little to refuse on and is still
  judged against the tensor it returns. Separately, `ScoringVerificationPolicy` still fails open but now
  logs a backend that declares `ProviderKinds.Score` without serving it at **Warning** rather than Debug: it
  is a permanent wiring defect, not a transient failure. Detail in `docs/FIXES.md`.

- **A graph engine's vector collections could be forgotten ACROSS a task boundary.** The similarity-index
  address was `{engine}|{taskKey}|{scope}`, so two different triples composed to one collection — task `a` +
  scope `b|c` and task `a|b` + scope `c` — and forgetting either erased the other's enrichment vectors,
  while the unscoped semantic seed prefix-swept into a neighbouring task. The separator is now U+001F and
  the address has ONE owner used by both the write and read sides. **Vectors persisted under the old address
  are orphaned rather than migrated**: a deployment re-indexes, and enrichment rebuilds them on the next
  write. Task isolation itself (`docs/memory.md` §7) is unchanged — it was the address that leaked, not the
  rule. Detail in `docs/FIXES.md`.


- **A slow annotator or judge no longer fails the write or the recall it was only meant to advise.** Both
  model-in-the-loop memory seams are documented fail-open — a failing model degrades to "no subjects" or
  "no opinion" and the operation proceeds — but each rethrew `OperationCanceledException` ahead of that
  handler. An `HttpClient` timeout arrives as `TaskCanceledException`, **which is an
  `OperationCanceledException`**, so the seams failed CLOSED on the single likeliest failure a model-backed
  policy has. Affects `LlmMemoryAnnotationPolicy`, `LlmMemoryVerificationPolicy` and `GraphMemoryEngine`'s
  calls into both.
  <br>**The write path was the worse half**: annotation runs before the entry is stored, so a slow
  annotator lost the FACT rather than its subject edges. A caller's own cancellation still propagates
  unchanged — the two are now told apart by whether the caller's token is actually cancelled, the same
  distinction `HttpVectorTransport` and the OpenAI-compatible provider already drew.
  <br>**Nothing changes for a deployment with no annotator or verifier registered**, which is the default:
  both seams are opt-in. The promise now lives on both seam CONTRACTS, so a BYO policy is held to it too.

- **…and the same repair across every other fail-open handler in memory, which is what makes the promise
  actually hold.** These handlers NEST: one timeout from a BYO embedder crossed `SemanticSeedSource`, the
  graph engine's gather, the composite, and then the walk or the composition — four handlers, each
  documented fail-open, and a bare rethrow at any of them broke the promise of all of them. Every recall
  path, seed source, write-enrichment path and composing surface now degrades on a component's own deadline:
  `GraphMemoryEngine`, `LexicalMemoryEngine`, `SemanticMemoryEngine`, `CuratedMemoryEngine`,
  `CompositeMemoryEngine`, `MemoryComposition`, `MemoryWalk`, `SemanticSeedSource`, `SubjectSeedSource`.
  <br>**A behaviour change only for a BYO component that times out**, and only in the direction the docs
  already promised — a store, engine, embedder or vector store whose own deadline fires now degrades instead
  of throwing. A caller's cancellation propagates exactly as before, and a deployment on the shipped
  SQLite/Postgres/InMemory stores and the shipped `HttpVectorTransport` sees nothing change at all, because none of
  those raise a cancellation they were not asked for.
  <br>**Four seam contracts said otherwise and were corrected**, since a fixed behaviour with a doc still
  asserting the old one is the worse half: `IMemoryEngine.RecallAsync` said *"Only
  `OperationCanceledException` propagates, because cancellation belongs to the caller"*, and
  `IMemorySeedSource` said *"Cancellation … is always propagated"* one sentence after *"it must not throw
  for a transient fault"* — which an `HttpClient` timeout is both of. Each now states the test
  (`ct.IsCancellationRequested`) rather than the exception type.

- **ComfyUI told the router it accepted input media and then discarded it.** `ComfyUiProvider` declared
  `GenerationCapabilities.SupportsInputs` while never reading `MediaRequest.Inputs`. That flag is an
  admission filter — `GenerationCapabilities.Supports` excludes a backend from input-carrying requests when
  it is unset — so declaring it made the router **select** ComfyUI for exactly the work it could not do: a
  chained first frame or init image was dropped, the workflow ran as authored, and the render came back
  plausible and billed with nothing indicating the image had been ignored.
  <br>**The backend no longer declares the capability**, so the router routes such requests elsewhere, and a
  caller holding the provider directly now gets a `Failed` operation naming the workflow-graph route instead
  of a silent drop — nothing is posted, so nothing is billed. **This is a behaviour change for one case
  only:** a request that carried `Inputs` and previously produced a wrong render now fails fast or routes to
  another backend. A ComfyUI caller who references the image from the graph itself is unaffected, which is
  every correct caller — such a request carries no `Inputs`, and the filter only applies when it does.
  <br>Guarded by a new backend-agnostic contract fact, so the class cannot return on any backend: every HTTP
  backend is now handed an input and must either use it or refuse. Written against the unfixed tree it
  failed for ComfyUI alone and passed for OpenAI, Automatic1111 and fal. `docs/FIXES.md`,
  `docs/task-archive.md` Part 124.

- **`ProviderKinds.Model3d` documented a chain that does not exist.** Its XML doc claimed a 3D asset
  "chains into `Image` and then `Video`". No image or video backend accepts a mesh, so the 3d→image edge is
  a rasterization rather than a generation and this platform performs none — and a mesh backend's own
  `image/*` artifacts are usually UV texture atlases, which chain mechanically and render as a flattened
  skin. The doc now says so. Surveyed in `docs/task-archive.md` Part 124; no code depended on the claim.

- **Documentation citations that named a section which no longer exists.** `docs/memory.md`'s
  `## 8. What is NOT measured` was folded into `## 7` with §9/§10 left un-renumbered, and seven citations
  across six files kept pointing at it; two more named a `TASKS.md` heading removed when its items were
  archived. All repointed, with the WORDING repointed too — §7 now records the scale blind spot as measured
  rather than conceding it.
  <br>**`check-links` grew a third half so this class cannot recur**: it already asked whether a PATH exists
  and whether a Part reference names the right record, and now asks whether a `§N` names a heading that is
  there. Built only after measuring — 100 citations over the pre-fix tree, 12 flagged, 8 real defects, every
  false positive inside the historical archive — because the prior from an earlier all-paths check was ~45
  hits and zero defects. `docs/task-archive.md` Part 107.

- **An AUTHORED `Headline` survives a re-remember that does not restate it.** `MemoryWrite.Headline` is
  null-means-unstated; the engine derives a truncation of the content when you supply none, and the store
  then overwrote with it — so refreshing a fact silently replaced your own one-line summary with a
  machine-made one. Naming a headline still applies it, so corrections are unchanged.
  <br>Third instance of one defect this release fixes (with `Grade` and `Metadata`): **a caller's "I did not
  say" was resolved by the engine and written to the store as though they had said it.** `docs/DECISIONS.md`
  **D91**.

- **Correcting a fact's `Metadata` on a re-remember now works.** It was WRITE-ONCE — present in every
  backend's INSERT and absent from the update — so a caller fixing a mistyped `source_ref`, or attaching
  anything it learned after the first write, was ignored with no error and no way to tell. The only route to
  a correction was delete-and-rewrite, which discards the entry's id, its edges, its decay state and its
  subject links.
  <br>It now follows the rule its sibling `Signals` already had, and which sat one line above it in the same
  statement: **an absent (null or empty) bag keeps what is stored; a supplied bag REPLACES it.** Replace, not
  merge — keys you do not restate are gone, because merging would make removing a key impossible. No API
  changed; the distinction was already on the wire. `docs/DECISIONS.md` **D91**.

- **Re-remembering a fact without restating its grade no longer DEMOTES it.** `MemoryWrite.Grade` defaults
  to `MemoryGrade.Inherit`, which resolved to the engine's role before the store ever saw it — so "the
  caller said nothing" and "the caller said `Associative`" arrived as the same value, and refreshing a fact
  previously marked `Authoritative` silently made it ordinary. It then lost decay-immunity, prune-immunity,
  its reserved recall slot and untruncated content, and became prunable. Design §5.7.0's objective (1) —
  never lose an authoritative fact, the one guarantee with no acceptable failure rate — is about precisely
  that entry.
  <br>**`Inherit` now inherits from the ENTRY on a re-remember** and from the engine's role only on a
  genuine first write, where there is nothing to inherit from. Naming a grade still applies it, so both
  promotion and deliberate demotion are unchanged; an annotator's SUGGESTED grade counts as unstated, which
  is `RememberAsync`'s existing "a model may advise, never overrule the application" rule applied across
  time rather than only within one call.
  <br>If you worked around this by always restating the grade, that is now belt-and-braces and harmless to
  keep.

- **A transient PATH lookup failure no longer makes an installed CLI look absent for the life of the
  process.** `ProcessRunner` caches resolved command paths in a process-wide table, and it was caching the
  FAILURE too — so one `where.exe` spawn that could not start (load, an AV hook, a dead PATH entry) pinned
  the unresolved name permanently, and every later `IsAvailable` reported a perfectly good `claude` or
  `codex` install as missing. Silent, permanent, and indistinguishable from the CLI not being installed.
  <br>Only a successful resolution is cached now. A genuinely missing command costs one extra locator spawn
  per call, which is the right way round: a command that is absent is absent once, while one wrongly
  believed absent stays wrong until the process restarts. No API changed.

- **Removing graph memory now reaches the SIMILARITY INDEX, not only the graph store.** With an
  `IEmbedder` and an `IVectorStore` wired, every write is indexed with the entry's **full content as the
  vector payload** — and neither `ForgetAsync` nor `PruneAsync` touched that store, so a consent withdrawal
  (`IForgettableMemory`, the path `docs/DECISIONS.md` **D72** requires to be COMPLETE) left the content
  readable at rest, and pruning left orphans that still cost a `SemanticSeedOptions.K` slot on every later
  recall.
  Both verbs now clear it.
  <br>**Only a deployment that registered both an embedder and a vector store was affected** — nothing else
  ever wrote a payload. An orphan could never surface as a recall item, because the gather path drops an id
  the node store no longer resolves, which is why the symptoms were data at rest and a quietly wasted seed
  slot rather than a wrong answer.
  <br>**No API changed, and no removal now deletes more than it did.** `ForgetAsync` clears the index
  before the nodes, so a failure leaves the call retryable rather than reporting success over surviving
  content; `PruneAsync` orders the other way, because there the cheap failure is an orphan. Collection
  addresses are derived from the records being removed rather than prefix-matched, so a task whose key
  contains the separator cannot have a sibling task's index swept with it, and no
  `IListableVectorStore` is required. Pruning through the store's own path pays one extra scope census, and
  only when a vector store is wired. `docs/FIXES.md` has the mechanism.

### Internal (no public surface change)

- **`check-samples` refuses a compiled sample in a region the release stamp makes historical.** A fence
  under `## Unreleased` compiles on every ordinary run and is historical the instant the release workflow
  stamps that heading — so the census moved mid-pipeline and `verify` failed inside a release on a tree
  that was green minutes earlier (`docs/FIXES.md`). The gate now names the stamp and says where the recipe
  belongs; the changelog's own ONNX sample moved to the knowledge doc that already compiled it.

- **A rename retired on the API surface must now decide its PROSE half at rename time.** `check-docs`
  gained a pairing audit: a `retiredApiNames` entry whose names no hand-written `retiredTerms` rule matches
  fails the gate unless it records `proseExempt: '<why>'`. D157's renames had entered the surface registry
  alone, so README recommended `AddOnnxCrossEncoder(dir)` for a day while every gate reported clean — and <!-- drift-ok: the entry ANNOUNCING the audit names the miss it caught -->
  the audit's first run caught D159/D160's renames in the same state. Auto-deriving the prose rules was
  measured at 1,861 hits and refused as cry-wolf; the audit forces the decision, a human writes the rule.

- **The local `sd-cli` and ComfyUI backends are now MEASURED against real engines** (GEN-VERIFY;
  `docs/task-archive.md` Parts 261–262 and 264). One txt2img + one img2img render through
  `LocalDiffusionProvider` (the img2img default corrected — see **Breaking**), and the whole ComfyUI queued
  surface — probe, submit, poll, fetch, view, interrupt — over an image graph and a video-producing one,
  every documented default confirmed. Two live-gated suites are the durable instruments.

- **The codex agent-session tool-step mapping is now MEASURED, not inferred** (CLI12; `docs/DECISIONS.md`
  D35). codex-cli 0.155.1 was captured running real shell, file-edit, MCP and web-search tools; every
  inference held (no behaviour changed), so this is a confirmation plus a stub `TOOL_TURN` scenario and two
  tests. The shell item is `command_execution`; failure is top-level `status`/`exit_code`, which is what the
  reader already read.

- **The design record's prose-gate exemption narrowed to its seeds** (**D164**): the file's INLINE dated
  amendments — its present-tense contract tier — are scanned by `check-docs`/`check-links`/`check-samples`
  through a shared line mask, while the v0.1 seeds and the period-record blockquotes stay the record they
  are. The 2026-09-19 review found the whole-file hole had hidden D152–D158 from the file consumers are
  told to read first.

- **The always-on documentation tier is 60% smaller** — `CLAUDE.md` plus `.claude/rules/*` went from
  141,330 to 55,828 characters (~35k tokens to ~14k), which is what every session pays before it does
  anything. Nothing was deleted without a home: the per-gate narrative moved to the new **`docs/GATES.md`**,
  eleven traps to `.claude/knowledge/pitfalls.md`, the multilingual and scale measurements to
  `docs/memory-measurements.md` §5, the migration asymmetry to `.claude/knowledge/storage.md` §Migrations, and the
  `IMemoryGraphStore` default-body roster to `.claude/knowledge/extending-lyntai.md`.
- **New gate `check-dev-loop`** — `CLAUDE.md`'s command table is now GENERATED from `devtools/dev.mjs`
  plus `devLoopCommands`, the third authored-marker/generated-index gate after `check-backlog` and
  `check-pitfalls`. It replaced a 44,909-character hand-written section that documented 38 of 51 commands;
  an undocumented command and a registry entry naming no command both FAIL, so it cannot drift the way
  `dev.mjs`'s own usage string once did.

## 3.1.0 — 2026-08-23

Three more reports from applications on 3.0.x. Two are the same class as 3.0.1's and 3.0.2's — a wiring that
compiles, resolves, and can never run — and the third is a description that made a working feature look
inert. Reasoning: `docs/DECISIONS.md` **D87** and **D88**.

### Added

- **`LlmClientBuilder.UseCandidates(params LlmCandidate[])`** — a named client can state its fallback list
  outright, for the one thing deriving it from `UseProviders` cannot express: two MODELS of one backend,
  which is precisely the split naming a client exists for. A candidate outside the client's own pool throws
  at composition, since the router can never select it. `LlmClient`'s constructor gains a matching optional
  `candidates` parameter, `null` meaning "read the configured defaults at each call".

- **`GraphMemoryOptions.SubjectSeedK` (default `5`) and `SubjectSeedScan` (default `256`) — a recall can now
  reach an entry through the SUBJECT it was indexed under.** `AddMemoryAnnotation` records what each fact is
  about at a model call per write, and through 3.0.2 the only readers were the write path's own linking and
  the annotator's reuse list — so the handle `配偶` recorded against a fact whose text says `太太` was an
  index nothing could query. Matching is per script: a handle in a space-writing script needs a word boundary
  (`pairbond` must not match `repairbonded`), a spaceless one matches as a substring. Seeded entries are
  ordinary candidates — ranked, bounded by the caller's limit, never appended past it (**D88**).
  <br>**On by default, unlike `SemanticSeedK`**: a subject exists only because an annotator was registered
  and paid for. `SubjectSeedK = 0` restores the previous behaviour in one line.
  <br>**If you shipped an app-side subject lookup to work around this, DELETE it.** Engine-side matches
  arrive as ordinary ranked hits carrying real retrievability and degree, which an app-side append cannot
  have, and a dedup-by-reference workaround will simply skip them — leaving two implementations of one
  feature in one call path.

- **`MemorySubject.Matches(query, subject)`** — the read-side rule above, public for the same reason the rest
  of that type is: a BYO engine seeding from subjects has to ask the question the shipped one asks.

- **A fifth wiring finding: a graph member that records subjects and seeds no recall** — an annotator wired
  with `SubjectSeedK` (or `SubjectSeedScan`) at `0`. The same defect as the fourth finding, on the other
  index.

### Fixed

- **A named LLM client narrowed to backends outside the global candidate list can now route at all.**
  `AddLlmClient(name, c => c.UseProviders("ollama-chat"))` on a host whose `UseDefaultCandidates` names
  `claude-cli` resolved cleanly and failed every call — the router's PROVIDER set was narrowed while its
  candidate list still came from `LyntaiOptions`, so every candidate it tried was absent from its own pool.
  A name now narrows both together: the ids `UseProviders` declares become the fallback list, in the order
  given, inheriting any model the global list already pinned for that id. Naming no provider is unchanged
  (**D87**).
  <br>Reported by an adopter moving a memory judge onto a local Ollama; because both memory policies are
  fail-open, the visible symptom was **zero model calls and no error**.
  <br>**If you widened your GLOBAL candidate list to work around this, narrow it again.** The wider list
  stays valid, so nothing will fail and nobody will notice — which is the point: the widening exists only
  because of this defect, and left in place it keeps your DEFAULT client able to reach a backend it was never
  meant to.

### Breaking

- **Salience no longer votes on ranking: `ReciprocalRankFusionOptions.SalienceWeight` now defaults to `0`**
  (**D89**). No API changed — this is a BEHAVIOUR break, and it is under this heading because a recall
  returning a different ORDER is what a consumer needs to see here, not in a changed-defaults footnote.
  <br>**D45** already ruled `MultiplicativeRankingPolicy`'s rank boost off by argument (salience means "does
  not fade away", not "first priority"; store admission already delivers the former), while RRF's own weight
  shipped at `1` — so the two ranking policies disagreed and neither had been measured. Measured now across
  **two embedding models × five writing systems × five corpus shapes × 10 seeds**: `0` lowers `MissRate` in
  **every one of the 10 language×embedder cells** (mean −0.0530 on the ordinary shapes, −0.09 to −0.19 on
  `many-candidates`) for a mean pollution rise of +0.0088 — a 6:1 trade that design §5.7.0 accepts outright,
  since `MissRate` is objective (2) and `PollutionRate` (3) is explicitly not co-equal.
  <br>**Salience itself is unchanged.** Its other two consumers — decay resistance and store admission — are
  untouched, and this only stops it competing for rank position. The measured cost is that the junk share
  rises slightly on reachable noise, pinned by `MemorySalienceInversionTests` rather than left in a record.
  <br>**Set `SalienceWeight = 1` to restore the old behaviour** — one line, and the right move for a
  deployment whose salience signal is known to track relevance.

### Documentation

- **What a verdict does when `VerificationFilters` is `false`** — the default, and what that option's own
  docs recommend — is now stated on both `IMemoryVerificationPolicy` and the option. With filtering off a
  verdict still **promotes** every endorsed candidate to the front, before the caller's limit is applied and
  over a candidate set `VerificationDepth` deep, so it reorders the page and can pull onto it an answer that
  never fitted. Filtering adds *removal*; it is not the switch that makes a judge visible. **No behaviour
  changed** — the promotion has shipped since 3.0.0. The old wording enumerated only what a verdict does NOT
  do, and an adopter reasonably read that as "nothing", benchmarked a judge, saw an identical page, and
  concluded the seam was inert. Three deterministic facts now pin all of it, including the control: a judge
  endorsing what already leads returns a byte-identical page, which is a result about the corpus rather than
  about the wiring.

- **A recall MUTATES, so an A/B over `RecallAsync` must be paired and counterbalanced** — stated on
  `IMemoryEngine.RecallAsync` and in `docs/memory.md`. It reinforces what it returns and links those entries
  together, so running one arm to completion and then the other compares a cold graph against one the first
  arm warmed. The bias is silent and lands on whichever arm ran second.

## 3.0.2 — 2026-08-21

### Added

- **A fourth wiring finding: a graph member that embeds every write and seeds no recall.** An `IEmbedder`
  plus an `IVectorStore` turns enrichment on, so every write is embedded for novelty and similarity linking —
  while `GraphMemoryOptions.SemanticSeedK` defaults to `0`, so no recall reads any of it. You pay an
  embedding per write for nothing a recall consults, and the only symptom is recall quality. Reported by an
  adopter who spent most of a session finding it with every check green (**D85**, amended).

### Fixed

- **A graph recall with no scope now searches every scope of the task semantically**, as its lexical half
  already did (**D86**, amended). `GraphMemoryEngine`'s seeding built the literal collection
  `{Name}|{task}|{scope}`, so a null scope searched `{Name}|{task}|` — a name no write can create, since
  `MemoryWrite.Scope` is not nullable. One engine therefore held two different answers to "what does an
  unscoped recall mean", and the unscoped path was silently unimproved while the same query answered when a
  scope was named. Spanning needs `IListableVectorStore`; a store without it yields nothing there, exactly as
  before.

- **`MemoryComposition.Render` no longer leads with the separator when `basePrompt` is empty.** Both heading
  sites appended the blank line unconditionally and the return only `TrimEnd`s, so a consumer building a
  standalone BLOCK — rather than appending to a prompt — got two leading newlines to strip. The blank line
  separates the sections from the prompt above them, so with nothing to separate from it is not emitted.
  A non-empty prompt is unchanged, and a base prompt is still passed through verbatim, whitespace included.
  <br>Reported against 3.0.1 by an adopter that had taken `Render` (**D83**) the day it shipped. Both uses
  are now stated as first-class on the method's own doc: pass a prompt to append to it, pass `""` for a block.

## 3.0.1 — the memory seams two adopters had to work around (2026-08-21)

Five reports from applications that adopted 3.0.0, all in the memory subsystem, all the same class of defect:
a registration that compiles, resolves, and can never run. **Additive only** — every change is a new member,
a new type or a new overload, and the shipped defaults are unchanged. Reasoning: `docs/DECISIONS.md`
**D83–D86**.

### Added

- **`MemoryComposition.Render(basePrompt, items, options)`** — the formatting half of `ComposeAsync` with the
  engine taken out, for a consumer that does its own retrieval (**D83**). `ComposeAsync` now calls it, so the
  two cannot diverge. It takes `IReadOnlyList<MemoryItem>` because composition reads nothing else off a
  recall.
- **`CuratedMemoryEngine.Grade`** — an optional `Func<CuratedMemory, MemoryGrade>` consulted on the read
  path, so ONE catalog can mix the owner's typed facts with what an assistant inferred (**D84**). Null keeps
  every entry authoritative, exactly as before. Reachable from the builder as
  `UseCurated(kind, grade, label)`, a separate overload rather than a third optional parameter — appending
  one is source-compatible and not binary-compatible, and an overload costs nothing. (**D18** would have
  permitted the break as a documented one; it simply was not needed.)
  <br>`Supported` deliberately stays `Authoritative`: the store has no grade column, so the engine can READ a
  grade the deployment encoded in `Metadata` but cannot WRITE one, and widening would route associative
  writes to the catalog instead of to the engine that can decay them.
- **`CuratedMemoryEngine` accepts `kind: null`** — read every section of the catalog through one member,
  still bounded by the query's limit; that member is read-only, and says so, because a write has no section
  to go in.
- **`MemoryWriteRouting` + `MemoryEngineBuilder.FanOutWrites()`** — send a write to every member that can
  hold its grade instead of only the first (**D85**). Without it, `UseGraph().UseSemantic()` leaves the
  semantic member's store permanently empty. Opt-in: N stores means N writes, and an `Inherit` write is
  stored by each member at its own role.
- **A wiring check, logged at Warning when the engine factory is built**, plus
  `MemoryEngineBuilder.StrictWiring()` to make it a startup failure (**D85**). It reports a member no write
  can reach, and an `IMemoryVerificationPolicy` / `IMemoryAnnotationPolicy` registered where no engine can
  consult one — the case an adopter hit with `AddMemoryVerification()` on a blend with no graph member.
- **`IListableVectorStore`** — an optional capability over `IVectorStore` (`ListCollectionsAsync(prefix)`),
  implemented by all three shipped stores (**D86**).
- **`SemanticHit.Scope`** — which scope a hit came from, populated on a cross-scope recall.

### Changed

- **`ISemanticMemory.RecallAsync`'s `scope` is now `string?`, and null means "every scope of this task"**,
  bounded by `k` (**D86**). Through 3.0.0 a null scope searched a collection that never exists, so a consumer
  treating scope as an optional filter got nothing on its ordinary path — silently, because an absent
  collection and one holding no match are the same empty list. `SemanticMemoryEngine` passes a null
  `MemoryQuery.Scope` through instead of returning empty.
  <br>**Not a signature change** (nullability annotations only), so nothing rebinds — but a BYO
  `ISemanticMemory` declaring `string scope` will see **CS8767**, a warning, until the parameter is
  annotated. `ForgetAsync` stays scope-mandatory on purpose.
- `UseCurated`'s `kind` is annotated `string?`. Same: an annotation, not a signature.

## 3.0.0 — the memory retention model, and the 3.0 pre-freeze review (2026-08-17)

**Upgrading from 2.5? Start at `docs/migration-2.5-to-3.0.md`.** It is the ordered path with a worked
before/after; this section is the inventory. Entries below cite that guide's **§Checklist**, whose sixteen
items are ordered by what each fix depends on — so "checklist 5" is an item number there, not one of the
guide's eight explanatory Steps. The reasoning for each change is `docs/DECISIONS.md` (**D45–D82**), and
what each working pass actually did is `docs/task-archive.md`.

> **This section records NET effect, not the order things landed.** 3.0 had a long development window in
> which several things were introduced and then changed again before release — a forgetting curve became the
> default and was later deleted, two constructor parameters were made plural and then renamed, a guard was
> added and then removed once its cause was fixed properly. A consumer upgrading from 2.5 meets only the end
> state, so that is what is written here. The step-by-step history is the commit log and the task archive.

### Breaking

**Memory — the retention model (D45–D62).** This is the bulk of 3.0 and the migration guide covers it in
order; the surface changes are:

- **Every policy seam takes one naming shape, `IMemory<Domain>Policy`** (**D47**). Two of the four reached a
  2.5 consumer and are real renames: `IMemoryClock` → `IMemoryAgePolicy` (there was never a clock — age is
  interference) and `IRetrievabilityPolicy` → `IMemoryRetrievabilityPolicy`. Implementations whose own names
  carried the retired word moved with them (`PerWriteClock` → `PerWriteAgePolicy`, and its three siblings).
  The other two seams are new in 3.0 and never shipped under any name. *Upgrade: checklist 1.*
- **The retention types moved into four domain namespaces** — `Lyntai.Memory.Interference` (age),
  `.Forgetting` (retrievability), `.Modulation` (retention), `.Salience`. No type's shape changed: the fix is
  an added `using`. `MemoryDecayState`, `MemorySignals` and the engine/storage contracts stay at the root.
  *Upgrade: checklist 1.*
- **`GraphMemoryEngine(memoryClock:)` is `agePolicies:` and takes a COLLECTION** — age and salience are
  plural seams now, because writes/characters/elapsed-time are different ASPECTS of "how much happened"
  rather than competing answers (**D48**). Each plural domain owns a composition policy; the engine composes
  nothing itself. Source-breaking only for a named-argument caller. *Upgrade: checklist 9.*
- **`IMemoryRetrievabilityPolicy.Reinforce` returns `MemoryDecayState`, not `double`**, so a richer model has
  somewhere to put what it owns — which `DsrRetrievability` immediately used for `Difficulty` (**D57**).
  Build the return with `with`, never from scratch. *Upgrade: checklist 3.*
- **Every retrievability and salience policy declares a `Provenance` bit**, so "never computed" is
  distinguishable from "computed as zero". Exactly one bit, never `None`; bits 32–62 are a consumer's own
  range and bit 63 is never set (both stores are signed 64-bit). *Upgrade: checklist 3.*
- **`IMemoryAgePolicy` gains `Age(MemoryAgeSample)` and a `Kind`.** Age is DERIVED from three primitives a
  store now tracks unconditionally rather than read from an accumulator, which is what makes a policy swap
  safe. `BurstDampenedAgePolicy` declares `Accumulating` because its position is path-dependent — it is the
  shipped default, so the default path is unchanged. *Upgrade: checklist 3.*
- **`IMemoryGraphStore` gains FIVE required members** — `DeleteAsync`, `RecordReviewsAsync`, `ReviewsAsync`,
  `RecordSubjectsAsync`, `NodesBySubjectAsync`. All are compile errors naming the member. `KnownSubjectsAsync`
  is the one addition with a default body. A store that does not want subject linking may no-op the subject
  pair; subjects steer LINKING and never recall. *Upgrade: checklist 4.*
- **Six records gained trailing members, so every positional `Deconstruct` of one needs more variables.**
  `MemoryDecayState` (`Signals`, `Difficulty`), `MemoryQuery` (`RankingPolicyName`), **`MemoryRecall`
  (`Answered`)**, and the store contract's `GraphNode` / `GraphNodeWrite` / `GraphTouch` / `GraphNeighbour`
  (signals, the three age primitives, provenance, difficulty). Additive in SOURCE for construction — every
  positional `new` still compiles — but BINARY-breaking, because C# bakes trailing-default call sites in at
  compile time.
  <br>**`MemoryRecall` is the one to check first**, because it is the only one on this list a consumer holds
  without implementing anything: it is what `RecallAsync` returns, and `var (items, ran) = recall;` no longer
  binds. `Answered` is 3.0's abstention signal — `true`/`false`/`null` for "a judge said something answered",
  "a judge said nothing did", and "nothing judged", which are three different facts.
- **`Stability` has ONE meaning, enforced by a contract fact**: the position delta at which retrievability is
  `0.5`. FSRS anchors at 90%; adopting that convention would silently reinterpret every stored value, so the
  fact exists to make it unshippable.
- **`MemoryRetentionPolicy` is `MemoryEvictionPolicy`** (and `LyntaiOptions.MemoryRetention` is <!-- drift-ok: the entry announcing a rename must name what was renamed -->
  `.MemoryEviction`, its `Eviction` property is `Mode`) — a rename resolving a collision 3.0 created. The
  seam `IMemoryRetentionPolicy` *lengthens* a half-life; this storage type *removes* entries, and in .NET
  `IFoo` reads as the interface of `Foo`. Same namespace, same presets, same behaviour, no schema change.
  *Upgrade: checklist 2.*
- **`IForgettableMemory` is SPLIT; `PruneAsync` moves to `IPrunableMemory`** (**D72**). The two verbs answer
  different questions — a forget must be COMPLETE, a prune is best-effort — and one interface forced an
  engine to claim both or neither, which a vector store cannot honestly do. Which members a removal visits is
  the new `IMemoryRemovalPolicy`. *Upgrade: checklist 13.*
- **`CompositeMemoryEngine` implements the removal capabilities, and `IForgettableMemory` gains
  `ForgetAsync`** (**D63**). Through 2.5.x the shipped memory subsystem had **no supported way to delete
  anything**: `Build` returns a composite for every registration, and the composite implemented neither.
  Removal fans OUT to every capable member and sums; a blend where none can remove throws rather than
  reporting `0`.

**Memory — changed defaults, which move behaviour without a compile error:**

- **`DsrRetrievability` is the only shipped forgetting curve** (**D49**). `HalfLifeRetrievability` and
  `HalfLifeOptions` are **DELETED with no restore path** — their central `× 1.5` reinforcement was admittedly
  unmeasured and compounded to 2.1× over a four-touch batch. **No data migration**: `Stability`'s unit
  contract is what made deleting a curve free. *Upgrade: checklist 5.*
- **`ReciprocalRankFusionPolicy` is the registered ranking default**, having beaten the multiplicative policy
  on the corpus's `topical` class in all six shapes (**D82** for why it ranks by competition).
  `MultiplicativeRankingPolicy` stays shipped and is one line to restore. *Upgrade: checklist 5.*
- **`DsrOptions.ReinforceGain` ships at `0` — a recall refreshes an entry's age but no longer lengthens its
  half-life** (**D54**). The single biggest behavioural change in 3.0, and the one that changes what an
  existing store returns without you touching anything. *Upgrade: checklist 5.*
- **An authoritative fact takes a slot WITHIN a recall's limit and displaces ordinary hits** (**D56**).
  Design §5.7.0 makes "never lose an authoritative fact" the only objective with no acceptable failure rate;
  the first measurement lost all three facts in all five languages. `GraphMemoryOptions.AuthoritativeReserve`
  bounds how many slots exact facts may take. **A small-limit recall returning fewer ordinary hits is the
  promise working.** No schema change — only the ordering was wrong. *Upgrade: checklist 6.*
- **`GraphMemoryOptions.HopAttenuation`, `.RelativeFloor` and `.SalienceRankWeight` moved to
  `MultiplicativeRankingOptions`** (`Lyntai.Memory.Ranking`), which validates on construction where
  `GraphMemoryOptions` accepted anything — a value 2.5 took in silence can now throw at startup.
  *Upgrade: checklist 7.*
- **`UseGraph` gains `retrievability`, `ranking` and `namedRankingPolicies`; `MemoryQuery` gains
  `RankingPolicyName`.** Source-compatible, binary-breaking. A curve and a ranking policy are both per-engine
  now (**D50**), and one call can select an alternate by name.

**Generation:**

- **`Lyntai.Generation` is no longer exempt from the SemVer promise** (**D70**). The package shipped <!-- drift-ok: the entry announcing the withdrawal must name what was withdrawn -->
  EXPERIMENTAL from 2.0.1 and the exemption is **withdrawn**, not merely satisfied. Nothing stops compiling;
  what changes is that these backends are now frozen, and a wire format differing in SHAPE rather than in a
  value is a major-version risk taken deliberately.
- **`IGenerationRouter` gains a third door, `StreamAsync`** (**D67**) — required, so a hand-written router
  must add it. Before this a backend advertising `GenerationDelivery.Stream` was unreachable through the
  platform. *Upgrade: checklist 14.*
- **`GenerationRouter` is a TRUST BOUNDARY: a backend that throws is classified and fallen over rather than
  propagating** (**D64**). Behavioural, with no compile-time signal — a caller catching an exception out of
  `GenerateAsync`/`SubmitAsync` now receives a verdict instead. Inline ADVANCES; a thrown SUBMIT is
  `Inconclusive` and SURFACES, because submitting commits the spend and advancing would buy the same render
  twice. The caller's own cancellation still propagates.
- **Every generation backend registers with a configure callback** — `AddOpenAiImageProvider(o => …)` and its
  four siblings, matching the rest of the library. The four HTTP options types became mutable classes, so
  `with` expressions and value equality on them no longer work, and the three `required BaseUrl` members
  gained the default their own documentation already named. *Upgrade: checklist 11.*
- **`GenerationBackendsTool` takes an optional `GenerationOptions`** — source-compatible, binary-breaking.
  *Upgrade: checklist 15.*

**Jobs, CLI, and the naming sweep:**

- **`IJobStore` gains `TryAcquireSlotAsync`, `ReleaseSlotAsync` and `HeartbeatSlotsAsync`** for the
  cross-process job cap (**D73**), plus `PollAgainAsync`. A store that does not want the cap returns `null`
  from the acquire — a visible refusal rather than a silently ignored limit. *Upgrade: checklist 10.*
- **`ICliProviderDialect.BuildCompletionArgs` takes the tool-host args** and the engine no longer appends
  them (**D65**). Appending is correct for a CLI whose argv ends in options and wrong for one ending in a
  positional: on `codex` the MCP config landed in the prompt slot, so the tools were absent and **the turn
  was spent**. *Upgrade: checklist 13.*
- **The 3.0 naming sweep — names that MISLED are changed, names that merely differed are not** (**D66**).
  All source-level; seven retired spellings are fenced by `check-api-vocabulary`.

  | was | is |
  |---|---|
  | `MemoryCompositionOptions.AuthoritativeReserve` | `AuthoritativeCharacters` |
  | `MemoryEngineBuilder.Reserve(characters)` | `ReserveCharacters(characters)` |   <!-- drift-ok: a rename record NAMES the retired spelling -->
  | `IProviderInstallation` | `IProviderProbe` |   <!-- drift-ok: a rename record NAMES the retired spelling -->
  | `GraphMemoryEngine(policy:)` / `UseGraph(policy:)` | `retrievability:` |
  | `CuratedMemorySections(task:)` | `taskKey:` |
  | `MemoryProvenance.EnsureEachBitIsSingleRealAndUnique` | `ValidateProvenanceBits` |   <!-- drift-ok: a rename record NAMES the retired spelling -->
  | `IMemoryRetentionCompositionPolicy.Compose` | `StabilityFactor` |
  | `IMemorySaliencePolicy.Appraise` / `IMemorySalienceCompositionPolicy.Compose` | `Signals` |
  | `SummedAgeComposition` / `MultiplicativeRetentionComposition` / `MaximalSalienceComposition` | `…CompositionPolicy` |   <!-- drift-ok: a rename record NAMES the retired spelling -->
  | `LocalDiffusionOptions.Strength` | `DenoisingStrength` |
  | `UseDefaultGenerationCandidates(candidates:)` | `providerIds:` |
  | `IMemoryReapPolicy` / `MemoryReapKind` | `IMemoryRemovalPolicy` / `MemoryRemovalKind` |   <!-- drift-ok: a rename record NAMES the retired spelling -->

  <br>**The sharpest row:** `AuthoritativeReserve` named TWO quantities — recall SLOTS on
  `GraphMemoryOptions`, prompt CHARACTERS on `MemoryCompositionOptions` — in one namespace, with different
  null conventions, both reachable from a single builder chain. Reading "reserve 2" as slots set a
  two-character budget, truncating every authoritative fact to nothing. The slots one keeps its name.
  <br>**Deliberately NOT renamed** (**D66**): `LlmRequest req` vs `request` (74 signatures), `httpClient` on
  ten builder extensions, and `AgentStreamEvent`'s eight suffix-less subtypes. All real inconsistencies; none
  makes a reader believe a false thing, and a break must buy a reader something.
- **`MemoryEngineComposition` and `BudgetedGenerationRouter.RecordAsync` are now `internal`** — neither had
  an external caller.

### Added

- **Long-term memory can be told what a fact is ABOUT** — `AddMemoryAnnotation` has a model label each write
  with stable subjects, and entries about the same entity become connected. This is the fix for the measured
  no-graph floor: "my spouse is Alice", "she works at a hospital" and "we met in Kyoto" share no
  distinguishing word in any language, so no lexical or co-activation mechanism can link them.
- **`AddMemoryVerification`** — a model judges which of a recall's candidates actually ANSWERED the query
  (**D59**). It can RESCUE a low-ranked hit, records the outcome in the review log, and fails open: any
  failure yields "no opinion", never "nothing was relevant".
- **`JobOptions.GlobalMaxConcurrency`** — a job cap across every process sharing one store (**D73**). `0`
  (default) is the pre-3.0 unbounded behaviour with no extra round-trip.
- **The streaming contract carries native tool calls** (**D71**), so an agentic turn can finally stream —
  and a second capability says whether a given stream delivers them.
- **Streaming generation is reachable through the router** (**D67**), governed and throttled like the other
  two doors, with exactly one terminal chunk guaranteed.
- **Every unmeasured generation wire mapping is a host option** (**D69**) — fal's status vocabulary and cost
  fields, ComfyUI's response field names, and the whole `sd-cli` argv plus an `ExtraArgs` escape. A host that
  meets the real format edits configuration instead of waiting for a release.
- **`LocalDiffusionOptions.Accelerator` and `MaxDimension`** (**D68**) — the render size ceiling is DERIVED
  from a declared accelerator (`Cpu` derives a measured 768, `Gpu` derives none), never probed.
- **The review log** — one row per reinforcement, with a nullable `Verified`, so parameter fitting finally
  has something to read and the log can contain FAILURES rather than only successes.
- **Named LLM clients** — `AddLlmClient("memory-fast", c => c.UseProviders(…))`, resolved by name, so the
  memory subsystem's model calls can use a different backend from the chat path.
- **`NeutralSaliencePolicy`** — the supported way to turn salience OFF. Registering an empty collection does
  NOT do it: that means "take the shipped default", which is the one thing a consumer who wants nothing
  would try.
- **New memory knobs:** `SemanticSeedK`, `RecallReinforceCap`, `ReinforceOn`, `Reinforcement`,
  `ExpandCharBudget`, `AuthoritativeReserve`, `LogReviews`, `VerificationFilters`.
- **`JobOutcome.Poll`** — "not finished, and nothing went wrong; look again", which the contract had no word
  for.
- **`LlmRequest.Reasoning`** — ask a backend for no intermediate reasoning. Advisory; a backend that cannot
  express it ignores it. Measured stakes: ~25s versus ~1.5s per memory judgement.
- **Three cross-backend memory rules now have ONE definition each** — `MemoryRelevance`, `MemorySignals`,
  `MemorySubject` — plus `Lyntai.Storage.ScriptProfile`, the single home for every language-dependent
  tokenization decision (**D55**).
- **`Lyntai.Storage.KeyedLock<TKey>`** — an async lock per key with a table bounded by keys in flight. Both
  relational job stores hold one by job id around the step-log read-modify-write, so step reporting
  serializes per JOB rather than per store (one store-wide gate used to hold every concurrent job's
  reporting behind two database round-trips). Reusable by a BYO relational backend the way `JobStoreSql` is.

### Changed

- **Keyword recall matches TERM-WISE on every backend, and works in scripts that write no spaces** (**D55**).
  One tokenization for all three stores; a multi-word CJK query previously produced no search terms at all.
- **3.0 ships ONE memory migration, not six.** `M202608121100_MemoryRetentionModel` folds every unreleased
  memory change (**D9**); `M202608081215_MemoryGraph` is deliberately NOT folded in, because it shipped in
  2.5.0 and editing a migration a database has recorded by number is silently skipped. A fresh database
  applies **12** on SQLite and **13** on Postgres — the extra is a trigram index on `headline`, which SQLite
  does not need because its FTS5 mirror has covered it since the graph store shipped. The schema goldens,
  captured pre-squash, are the proof.

### Fixed

**Correctness a consumer can observe:**

- **A blended memory engine ignored `MemoryQuery.Limit` and `CharBudget`**, so an N-member blend returned up
  to N× what was asked for and could spend N× a prompt budget.
- **`ExpandAsync` accepted `hops` and `charBudget`, advertised `hops` to models, and ignored both.**
- **A curated engine's query-less recall returned the entire catalogue, unbounded.**
- **A failing embedder at recall emptied the whole recall** instead of degrading to the lexical hits.
- **A deleted memory left its SUBJECT rows behind on both SQL backends** — unbounded growth, and a recycled
  node id inherited the dead entry's links.
- **`GraphMemoryOptions.MinRetrievability` was read by nothing**, so `PruneAsync` with no explicit floor was
  a no-op.
- **A recall could return MORE entries than its own `Limit`.**
- **A durable render polled a backend that could never answer, forever** — fal reported every failure as
  "still running", so a dead render was never dead-lettered, never failed and never completed.
- **A CLI turn that finished cleanly could be reported as a stall, and paid for twice.**
- **A streamed turn that produced prose AND a tool call silently DROPPED the call** — no error, no verdict.
- **An OpenAI-compatible backend reporting a failure at HTTP 200 was never classified**, so the request was
  retried against a backend that had already refused it.
- **A headline-only query found the fact on SQLite and nowhere else**; authoritative facts are now genuinely
  admitted to a recall on every backend, and one the query never matched reports `Relevance` 0 everywhere
  rather than three different answers.
- **The in-process stores ranked by recency where their own interface docs promise matched-term count.**
- **Vector search now breaks a tie by id on every backend**, so top-k is repeatable.
- **A connected entry's decay was computed from two different age units at once**, and pruning papered over
  it by refusing to delete any connected entry — leaving a genuinely unretrievable one unreapable forever.
  All three age axes now speak one unit; the shipped default is byte-identical on every axis.
- **A non-finite value could reach persisted state** from three directions — an age tick, a `Difficulty`
  through the reinforcement path, and five `DsrOptions` that shipped unguarded. `MaxStability = NaN` was
  silent, permanent data corruption reachable from configuration.
- **A stability ceiling capped GROWTH but also CUT what was already stored** — a stored `100000` came back
  as `2000`, a 50× shortening, violating `Reinforce`'s own written guarantee.
- **A ranking score could reach `+Infinity` from finite inputs** in all three policies, and with
  `RelativeFloor = 0` that made the recall come back completely empty.
- **A salience below 1, or a non-finite one, behaved differently at every site that read it.**
- **`ElapsedAgePolicy` and `BurstDampenedAgePolicy` disagreed with themselves** when one instance served
  several named engines — one engine's writes aged another's memories.
- **`MemoryRecall.Answered` was `null` on every DI-registered engine**, so 3.0's abstention signal was
  unreachable through the documented path.
- **`AddMemory()` silently ignored a registered annotation or verification policy** — the one-line path was
  the only one that did.
- **A connection refused BEFORE the first byte escaped `IGenerationRouter.StreamAsync` raw** instead of
  advancing to the next candidate — the submit door's never-reached-the-backend filter (whose own doc says
  it is submit-only) was on the stream door's catch, so the one failure class fallback most exists for was
  the one that skipped it, recorded no cooldown, and handed the caller an exception instead of a chunk.
- **A `MaxDimension` that is not a multiple of 64 was passed to `sd-cli` verbatim** — the clamp's ceiling
  outranked the engine's own multiple-of-64 requirement (`1000` went into the argv, 1000 % 64 = 40). The
  cap is now floored to a multiple of 64 before it can win.
- **`LocalDiffusionProvider.Capabilities` was captured once at construction** while enforcement reads the
  options live — so the late-provisioning pattern the registration docs advertise (flip `Accelerator` after
  a probe) moved the real ceiling and left the advertised one stale forever. Derived per access now.
- **A stream that carried prose AND finished for tool calls it could not assemble reported a clean `Ok`** —
  the "none could be assembled" failure fired only when no content had streamed, so the exact silent
  tool-call discard 3.0 fixed survived in its one remaining branch (content + a delta whose
  `function.name` never arrives).
- **`IMemoryEngineFactory.Get()`'s "only one registered" fallback was unreachable** through the standard
  registration path: the count included a composite's members, so the one engine a consumer registered
  under a non-`"default"` name threw "2 are registered". The fallback now counts engines, not index
  entries.
- **Two concurrent prompt-version saves on Postgres could surface a raw unique-violation** — the same
  `MAX(…)+1` race the conversation store already retries, unguarded in `SaveAsync`. Bounded retry now;
  SQLite needed none (its immediate transaction serializes writers), and a contract fact pins the guarantee
  on all three backends.
- **A tied subject list truncated differently on Postgres than on SQLite/InMemory** —
  `KnownSubjectsAsync`'s tie-break was the one text ordering in the graph-store family without
  `COLLATE "C"`, so WHICH handles survived the annotator's bounded reuse list depended on the database's
  locale (worst for CJK). Pinned by a contract fact that orders a tie the locale would reverse.
- **A slot acquired for the global job cap leaked forever if the claim that followed it threw** — a
  shutdown cancellation or one transient store fault in that window, and the per-worker heartbeat then
  renewed the orphan for the life of the process, silently shrinking `GlobalMaxConcurrency` by one each
  time. Every slot acquired by a pass is now handed back on its throw paths too.
- **A hung `where.exe`/`which` froze the first CLI call forever** — the locator's stdout was read
  synchronously and unbounded BEFORE its five-second exit bound, ahead of every inactivity clock
  `ProcessRunner.RunAsync` arms (a dead network drive on PATH is enough). Both pipes now drain
  asynchronously under the bound, and a locator that hangs is killed rather than waited on.

**Security and spend:**

- **Two MCP servers whose names differ only by `-` versus `_` sent one server's bearer token to the other's
  endpoint.**
- **The hosted MCP endpoint ran the application's tools with no guard gating at all**, and a thrown tool
  became an unrecoverable SDK error rather than the error observation `ITool` promises.
- **A tool-driven async render was never BILLED**, so a configured generation budget could not fire.
- **The memory subsystem's model calls are tagged `"memory"`** rather than billing to `"default"`.
- **`generate_backends` could block an agent for ~20 minutes**, and one throwing backend took the whole
  listing with it. Probes now run concurrently under `GenerationOptions.ProbeDeadline`.
- **ComfyUI and fal both reported a rejected credential as a failed RENDER**, which both benches the backend
  and tells a host nothing it can act on.
- **`PostgresMemoryGraphStore` opened every connection synchronously** — all fourteen sites.

**Documentation shipped to consumers:** two mangled sentences and three stranded `<summary>` blocks in
public XML docs, three class docs describing pre-3.0 relevance behaviour in the present tense, seven code
references to documents that no longer exist, and the migration guide's missing `KnownSubjectsAsync` note.

### Internal (no public surface change)

- **The relational stores share their materialization and, where the whole surface is dialect-free, their
  SQL** (**D77**, **D81**) — a column↔property mismatch is a silent null nothing can see, so two copies is
  two places for that silence to appear.
- **Every memory options record validates its domain through one guard** whose message is DERIVED from the
  check it makes (**D78**).
- **Comments have a written rule and a gate** — `.claude/rules/code-commentary.md` and `check-comments`.
  `src/` had reached 0.86 comment lines per line of real code, carrying 1.6× more prose than the decision
  log, the pitfalls record, the archive and the design contract combined.
- **Six new gates**: `check-counts`, `check-comments`, `check-links`, `check-samples`, `check-encoding` and
  `check-api-vocabulary`, plus tests for the guard scripts themselves — four of which had been failing
  PERMISSIVELY, printing a tick over an empty scan.
- **Contract coverage is now STRUCTURAL** across all seven memory policy seams, all five generation backends
  and every storage backend pair, rather than counted or asserted per-implementation.
- **New measurement sweeps**: `memory-enrichment` (why an embedder costs recall quality — the only sweep
  that calls a real model), `memory-verification`, `memory-annotation`, `memory-fan`, `memory-salience`,
  `memory-bounded`, `memory-reinforcement`.
- **A broken Postgres migration now FAILS the test suite instead of skipping it** — the fixture's catch
  covered container startup AND the migration, so a migration defect reported as "Docker unavailable" and
  the whole Postgres leg skipped, with a skip count identical to the Docker-down case the count heuristic
  watches for. The catch now covers container startup only.
- **`check-encoding` fails a tracked file it cannot READ instead of silently passing it** — a missing file
  (a pending deletion) still skips, but any other read failure is a file the gate cannot certify clean,
  the same split `check-sensitive` already carries.
- **`StorageFeature.None`'s doc no longer promises a version table nothing creates** — zero tag passes
  means the migration runner never executes for it, which is now what the doc (and a pin test) says.


## 2.5.0 — 2026-08-08

### Added

- **Named memory engines** (`IMemoryEngine`, `IMemoryEngineFactory`, `AddMemory()` /
  `AddMemoryEngine(name, …)` / `UseMemoryComposer(name)`) — several memory systems can now coexist in one
  application and are resolved **by name**, the way `IHttpClientFactory` resolves clients. Until now every
  memory surface was a single unnamed singleton, so an application wanting a *chat* memory and a *project*
  memory had to wrap all of it itself — the same wrapper in every consumer, and none of them able to share
  it. Registration is a DI collection keyed by `Name`, the same variation-point shape as `ILlmProvider`
  keyed by `Id` and picked by `ILlmRouter`, so a fourth kind of memory is a class plus a registration.
  Thin engines adapt the three existing stores (`IMemoryStore`, `ISemanticMemory`, `ICuratedMemoryStore`),
  and a **blend is itself an engine** (`CompositeMemoryEngine`), so naming, blending, remembering and
  expanding stay one concept. Optional abilities are separate interfaces (`IExpandableMemory`,
  `ILinkableMemory`, `IForgettableMemory`) an engine may also implement, and the composite forwards them by
  routing on `MemoryRef.Engine` rather than guessing — the regression that once made every queue-backed
  render unroutable in the generation router is pinned here by a test.
- **Prompt composition now protects exact facts from being crowded out** (`MemoryComposition.ComposeAsync`,
  `MemoryCompositionOptions`, `MemoryGrade`). Material carries a grade: **authoritative** content never
  decays, is never truncated to a derived headline, is allocated from a **reserved** character budget
  *before* any associative content is admitted, and renders in its own labelled section so the model is
  told which material is exact rather than left to infer it. Today's flat 4000-character budget fills in
  rank order, so a burst of loosely-relevant recall can push a hard constraint out of the prompt entirely
  while the prompt still looks full. Authoritative material that genuinely cannot fit emits an explicit
  `… N further authoritative facts omitted (budget)` line rather than disappearing, and an authoritative
  write is **routed** to an engine that can hold it or throws — never silently downgraded.
- **A one-line path that needs nothing implemented**: `AddMemory()` registers a working engine and backs
  `ChatOrchestrator`'s `IPromptComposer` with it. The fluent builder exists for applications that want to
  *differ*. A duplicate engine name or member label fails at **configure** time, and a member whose backing
  store is absent fails at **startup** naming the store — rather than resolving to a permanently empty
  memory section that reads exactly like "nothing matched".

- **Graph memory: entries that decay, connect, and open as an index** (`GraphMemoryEngine`,
  `IMemoryGraphStore`, `UseGraph()`). Recall returns **headlines** and withholds the full text until
  expansion, so a session opens on a cheap index and pays for depth only along the direction it turns out
  to need. Entries **decay** unless reused — retrievability is computed at read time from stored
  counters, so there is no sweeper and no background job — and each successful recall lengthens an entry's half-life,
  making repeated context durable while one-off noise sinks beneath fresher material. Decay only ever
  **ranks**;
  deletion stays explicit via `PruneAsync`. Entries **connect** model-free: whatever is returned together
  gets linked, the link strengthens on recurrence, and a later recall spreads through those links to reach
  material the query never matched.
- **The decay curve is a seam** (`IRetrievabilityPolicy`, `HalfLifeRetrievability`, `HalfLifeOptions`).
  Exposing the constants alone would settle the values while freezing the formula, so an application can
  tune the numbers *or* replace the model of forgetting, and neither choice forecloses the other. The
  default is registered, so nothing has to be implemented. Storage never evaluates the curve — a policy
  supplies a conservative `CandidateCutoff` and the store bounds its candidate set with plain division,
  which keeps a custom curve possible and avoids depending on SQLite's optional `pow`.
  `HalfLifeOptions.MaxStability` caps reinforcement: unbounded compounding multiplies a half-life by more
  than three thousand in about twenty recalls, which would silently give a frequently-recalled *associative*
  entry the durability of an authoritative one without any of its guarantees.
- **Decay is measured in what has HAPPENED in a memory, not in elapsed time** (`IMemoryClock`,
  `PerWriteClock`, `ContentSizeClock`, `ElapsedClock`, `BurstDampenedClock`). Each engine keeps a position
  that advances when something is written to it; an entry's age is how far that position has moved since it
  was last used. **A rarely-used memory therefore decays slowly and a busy one decays fast** — automatic,
  and the reverse of what wall-clock time gives you. Reading never ages anything. What the position
  *counts* is a seam with four shipped implementations, because "how much has happened" is genuinely
  ambiguous — writes, volume, or real time — and a project memory can decay on the calendar while a chat
  memory decays by volume in the same application.
  **Bursts saturate**, which is a correctness matter rather than a refinement: advancing once per write is
  linear, so a 500-item bulk ingest would age every pre-existing entry by 500 and erase everything known
  before it. A damped burst advances by about `ln n`, and its own entries start with a proportionally
  shorter half-life — so a long document neither wipes your memory nor is itself remembered in full.
  Consequences: no date arithmetic appears in any query (removing the hazard where SQLite's `julianday`
  returning NULL on an unparseable timestamp would silently exclude every row), and the decay constants no
  longer carry `TimeSpan`, which asserted a dimension the application had not chosen.
- **Decay buries an entry rather than cutting it** (`GraphMemoryOptions.RelativeFloor`). Recall ranks
  everything and hides only what falls far below the *strongest* hit, so a faint memory alone in a quiet
  engine still surfaces while the same memory under fresher material does not — and either way it stays
  reachable by reference or through a neighbour, reporting how faint it has become. Seeding applies no
  faintness bound at all; `MinRetrievability` now governs `PruneAsync` alone, where removing a memory is
  the explicit intent.
- **Connectedness feeds decay, and edges decay too.** A memory woven into a dense, repeatedly-reinforced
  neighbourhood now resists forgetting, while an isolated one fades — connections make an entry more
  *durable*, not merely more reachable. Symmetrically, edge weight decays with disuse
  (`HalfLifeOptions.EdgeHalfLife`), so a link that stops recurring stops pulling its neighbour into recall
  and stops propping it up; without that, every pair that had ever co-occurred would stay linked at a rising
  weight until spreading reached everything from everything. Both are read-time, so there is still no
  sweeper.
- **Graph memory persists** — `IMemoryGraphStore` now has SQLite and Postgres backends alongside InMemory,
  all held to one contract. SQLite indexes headline and content through an FTS5 **trigram** mirror (so CJK
  substring recall works, which a word-boundary tokenizer would silently return nothing for); Postgres uses
  a `pg_trgm` GIN index. Neither evaluates the decay curve: candidates are bounded by plain division
  against the cutoff the policy supplies, which is what keeps a caller-supplied curve possible and avoids
  depending on SQLite's optional `pow`.
- **Graph memory is available to the model**, not just to the prompt composer —
  `AddMemoryTools(engine, taskKey)` registers `{engine}_recall` and `{engine}_expand` as ordinary tools, so
  they reach the tool loop and the MCP bridge alike. Recall returns headlines and a `ref`; expand takes
  that ref and returns the full text plus what the item is linked to. Names are prefixed per engine rather
  than one multiplexed tool taking an engine argument, because the multiplexed form lets a model consult
  the *wrong* memory. `MemoryToolScope.Use(taskKey)` overrides the registered default for the current async
  flow, which a chat application needs since its task is per-conversation.
- **Similarity enrichment** — when an `IEmbedder` and an `IVectorStore` are registered, a new graph entry is
  also linked to its nearest existing neighbours (`GraphMemoryOptions.SimilarityK`, `MinSimilarity`). Pure
  enrichment on top of the model-free floor: without it the graph still forms from co-activation and
  explicit links, and a failing embedder costs an entry some links, never the entry itself. Connectedness may only ever *raise* retrievability, and `MaxConnectionBoost` bounds how far —
  which is load-bearing rather than cosmetic, since `CandidateCutoff` widens by exactly that factor and an
  unbounded boost would leave well-connected entries outside any finite cutoff, silently losing the very
  memories connectedness was meant to protect.
  **Several constants are unmeasured and say so in their XML docs** — the MEM-TUNE task closes them, and
  the three governing connectedness have to be measured *together*, since edge decay erodes the strength
  that feeds the boost.

Purely additive: `IMemoryStore`, `ISemanticMemory`, `ICuratedMemoryStore` and `MemoryPromptComposer` are
unchanged, and an application that never calls `AddMemory`/`AddMemoryEngine` observes no difference.
No new package. Designs: `local/superpowers/specs/2026-08-08-memory-engine-seam-design.md` (MEM1) and
`2026-08-08-graph-memory-engine-design.md` (MEM2a).

## 2.4.0 — 2026-08-05

### Added

- **An agent session can be given the host application's own MCP servers, on either CLI backend**
  (`AgentSessionOptions.McpServers`, `AgentMcpServer`, `McpTransport` — all neutral `Lyntai.Core`). Until now
  the only way to point an `IAgentSession` at app tools was `ClaudeAgentOptions.McpConfigPath`, so the two
  backends were interchangeable only for an agent that needed no app tools — and adopting `CodexAgentSession`
  meant spawning codex with **no MCP servers at all**, a silent capability loss rather than an error. The new
  type expresses **stdio** (command/args/env — how an app ships its own tools as a child process) as well as
  **HTTP**, and each adapter renders it in its own MEASURED vocabulary: claude an owner-only `--mcp-config`
  document deleted when the turn ends, codex repeated `-c mcp_servers.<name>.…` TOML overrides. A caller's
  existing `McpConfigPath` is kept **alongside** the rendered one (the flag takes a list), an `AuthToken`
  never reaches argv, naming a server does **not** pre-approve its tools, and an entry that cannot be
  rendered refuses the turn instead of being dropped. Additive — `McpServers` defaults to empty and no
  existing behaviour changes. Closes CLI14, filed by a consuming app; reasoning in `docs/DECISIONS.md` — the neutral MCP-servers option.

### Fixed — documentation

- **The README no longer says the codex agent session refuses `ResumeToken`.** It has been honoured since
  CLI13 (measured 2026-08-05 via the turn-free `codex exec resume --help`); the bullet describing the old
  refusal was left behind and now describes what actually happens, including the one token shape still
  refused and the unmeasured `SessionId`-on-resume caveat.

### Changed — behaviour

- **A CLI backend's own account of a failed turn now wins over the process exit code.**
  `CliProviderEngine.CompleteAsync` returned on a non-zero exit **before** parsing stdout, so a turn that
  reported its failure in band *and* also exited non-zero was classified from whatever happened to be on
  stderr. Measured on codex-cli 0.146.0 (2026-08-05, an account whose login had expired): the turn printed
  `{"type":"turn.failed","error":{"message":"… 401 …"}}`, exited non-zero, and carried nothing but ordinary
  startup chatter (`Reading prompt from stdin...`) on stderr — so the reply was `Failed` with the detail
  `exit 1: Reading prompt from stdin...`, which is neither the reason nor the right remedy.
  **Observable delta:** that call now reports the classified in-band verdict — here `AuthFailed`, which cools
  the host for the cooldown window rather than merely advancing — and the backend's own message as the
  detail, with the exit code kept as context (`exit 1: <message>`). A non-zero exit with **no** in-band
  failure is unchanged, as are the streaming path and both agent sessions (each of which already preferred
  the in-band terminal). This is the ordering `StatusAsync` has always used — parse the answer, then fall
  back to the exit code — which the completion path never had. Filed as CLI15 by a consuming app that hit
  the same shape in its own reader.

## 2.3.0 — 2026-08-05

_Everything below was finished before 2.2.0 was cut but landed **after** it: the release workflow runs against
the pushed branch, and this work had not been pushed, so 2.2.0 shipped without any of it (see
`.claude/knowledge/pitfalls.md` §Environment/tooling). Nothing here is in the published 2.2.0 packages — it ships in the next release._

### Fixed — the pre-release whole-library review (2026-08-05)

_A review of all twelve packages and the test suite, verified adversarially. Everything in **this** section is
detectable at compile time or observable only in a log or a metric; every change that a consumer cannot detect
at compile time is in **Changed — behaviour fixes…** below, disclosed one by one as `docs/DECISIONS.md` — the deferred-SemVer-strictness rule
requires. (They were split because the behaviour half was originally deferred to a major; the deferred-SemVer-strictness rule removed that
constraint and both halves ship together.) The `Lyntai.Generation` package is EXPERIMENTAL and exempt, so its
behaviour fixes are called out here as well as there._

- **A throttled STREAMING call now reports itself.** `RateLimitedLlmClient.StreamAsync` hand-rolled its
  refusal chunk and called neither the logger nor the counter, so a streaming-only workload being throttled
  reported **zero** on `lyntai.ratelimit.refusals` — the metric the feature ships to be observed through. The
  chunk the caller receives is unchanged; only the log line and the counter that were always meant to fire
  now do.
- **`AddRateLimit` no longer reports "no effective limit" at a consumer it is actively blocking.** A
  per-consumer entry with a zero rate is a deliberate burst-then-block, but the startup predicate required a
  *positive* rate, so a configuration consisting only of those logged "it will not throttle" while throttling.
- **A budgeted call no longer reads the usage total when nothing caps it.** `BudgetedLlmClient` issued a
  pre-call global read on **every** request even with no global cap configured — for the SQLite and Postgres
  trackers, a whole-table `SUM` per request. Now read only when a cap needs it, matching the generation twin.
  Refusal outcomes are identical in every configuration.
- **Dead-host state is dropped on recovery** rather than zeroed, so a long-lived process no longer retains an
  entry per configuration that ever recovered. Every reader already treated missing and zeroed identically.
  This matters more since cooldown began keying on a `ProviderKey`, which changes with every credential
  rotation.
- **A CLI dialect now sees the same line on both paths.** The buffered path split on `\n` and handed dialects
  a trailing `\r` from a CRLF-emitting child, while the streamed path stripped it. No shipped dialect was
  affected (both tolerate it); a third-party dialect doing an exact match was broken on one path only.
- **`Lyntai.Generation` (EXPERIMENTAL), two behaviour fixes.** `FalQueueProvider` **refuses** an input that
  carries only bytes instead of dropping it — the drop submitted, and billed, a text-to-video render for a
  caller who asked for image→video, and the result looked plausible. And `ComfyUiProvider` now distinguishes a
  transport failure from a terminal one when polling: an unreachable server or a 5xx reports `Running` (the
  render is still going), while a 4xx or an unconfigured base URL stays `Failed`, so a poll no longer abandons
  a live render — nor polls a dead id forever.

### Breaking — two documented compile-time breaks (2026-08-05)

Both ship in a minor under `docs/DECISIONS.md` — the deferred-SemVer-strictness rule, which allows a documented, compile-time-**detectable**
break while every consumer is first-party. Neither can bind silently: each is a compile error that names the
fix.

- **`OpenAiCompatibleOptions.ContextSize` → `OllamaContextSize`.** The option only ever affected the
  Ollama-native payload (`options.num_ctx` on `/api/chat`) and was silently ignored by every other flavour —
  including Ollama's *own* OpenAI-compatible `/v1` surface — so the generic name invited exactly the
  configuration that does nothing. The type (`int?`) and behaviour are unchanged; only the name says which
  backend it is for. Verified against the code before renaming.
- **`ICuratedMemoryStore.UpdateAsync` takes `taskKey` and `scope`**, inserted before `metadata` so the
  identity fields read in the same order as `AddAsync`. Named-argument callers are unaffected; a positional
  call that reached `metadata` or `ct` must move to named arguments — always a compile error, never a silent
  re-bind, since the types are not interconvertible. **Every BYO `ICuratedMemoryStore` implementation must add
  the two parameters.**

### Changed — behaviour fixes that a consumer cannot detect at compile time (2026-08-05)

**Read this section before upgrading.** Everything here changes what the library *does*, with no compile-time
signal. It ships in a minor under `docs/DECISIONS.md` — the deferred-SemVer-strictness rule, which amends the deferred-SemVer-strictness rule's third bullet while every
consumer is first-party — and the deferred-SemVer-strictness rule's entire price is that each change names its observable delta, which is what
this section is. (Storage and migration breaks remain major-bump material, unconditionally. None here.)

- **A repeated generation candidate is attempted once, and no longer costs the sole-candidate exemption.**
  Before, a list naming one backend twice called it twice per request *and* made `capable.Count == 2`, so
  `ExemptSoleCandidate` did not fire: the only capable backend was benched after one rate limit, and the next
  call returned a synthesized "every capable media backend is on dead-host cooldown" instead of the backend's
  own actionable verdict. Now repeats collapse (first wins, order preserved). Deduping is on the *resolved*
  (backend, effective model) pair, so `["fal", "FAL"]` is one candidate — but two different models at one
  backend are still two candidates.
- **A rejected media submission is now answered by the routing policy instead of always being penalized.**
  Before, every rejected `SubmitAsync` advanced *and* took a dead-host strike regardless of why. Now the
  backend's own rejection text is classified and the policy decides: a rate-limit/auth rejection benches
  immediately rather than taking 1-of-N strikes; a blameless one (`NotConfigured`/`Unsupported`) advances with
  **no** dead-host bookkeeping, so an unconfigured queue stays in rotation and a key set later is picked up;
  an unclassifiable one behaves exactly as before. **The one delta that can stop a fallback you were getting:**
  a rejection classifying as `Refused` (a content-policy body) now *surfaces* instead of being re-submitted to
  the next queue — matching the inline path. Restore the old behaviour with
  `policy.On(GenerationVerdict.Refused, FallbackAction.Advance)`.
- **A failed submission now names the backend's reason.** The message keeps its `no capable media backend
  accepted a 'video' job among [...]` prefix (substring checks still hold) and gains
  `— 'fal' said: <the backend's own words>`. `GenerationSubmission.ProviderId` is deliberately still empty on
  every non-accepting path, because `IGenerationRouter` documents empty as "no candidate accepted".
- **`LlmRouter` matches candidate ids case-insensitively**, like every other id lookup in the library. Before,
  `new LlmCandidate("OpenAI")` against a provider reporting `openai` matched nothing and produced
  `"no live candidate"` even as the only registered backend — reachable, because the pool guard deliberately
  accepts a slot whose case differs from the instance's `Id`, so such a provider was built, pooled, and never
  selected. Candidates differing only in id case now dedup to one. Affected: anyone relying on case to keep
  two same-named providers apart.
- **A streamed CLI completion is now bounded by an absolute clock, not only by child inactivity.** Before, a
  child that kept printing but never terminated streamed forever, since every line re-armed the inactivity
  window. Now `LyntaiOptions.MaxProviderTimeout` (default 30 min) is also a ceiling, raised to match a larger
  app-configured `TimeoutByConsumer` budget rather than clamping it. On expiry the process tree is killed and
  the stream ends in a terminal `Timeout` chunk naming the window that fired. **Not** applied to
  `ClaudeAgentSession`/`CodexAgentSession` — those are long-running agent turns and a wall clock there would
  kill healthy hour-long sessions.
- **An empty content event from a CLI dialect is no longer "delivered content".** It is ignored rather than
  yielded, so a stream with no other output now ends `Error(Failed, "no output produced")` and the router can
  fall over — where before it ended `Final`, a fully successful *empty* answer, and a zero-content first chunk
  committed the router's stream and disabled fallback for the whole turn. It also no longer suppresses the
  answer reported on a terminal `result` line. Both shipped dialects already guarded, so `claude` and `codex`
  users see no change; this moves the invariant into the engine so it no longer depends on third-party code.
- **The Ollama-native flavour sends image attachments.** Before, `/api/chat` was posted with text only and the
  attachment vanished — nothing on the wire, nothing logged — while the README promised images were sent. Now
  inline bytes travel as Ollama's own `images` array on the user turn, and a URL-only attachment (which
  `/api/chat` has no form for) is logged as undeliverable instead of vanishing. **Two directions of surprise:**
  a consumer who adapted to the drop now really sends images, so a text-only model may answer worse or error;
  and request bodies get larger.
- **A usage token count that is not an integral number no longer throws.** A fractional or out-of-range count
  from a gateway raised `FormatException` — escaping `CompleteAsync`, escaping a stream *mid-enumeration* after
  content had reached the caller, and breaking the documented "never throws" contract of both claude readers.
  It now reads as 0 and the call completes. A budget or telemetry line under-counts by that field instead:
  deliberate, since a usage count is telemetry and losing one beats failing an answer already paid for.
- **`ClaudeAgentSession` ends a turn once.** A transcript with two terminal `result` lines ended the session
  twice, and `RunAsync`'s last-one-wins fold turned a completed `Ok` turn followed by a stray error into
  `Failed` with empty text. The first terminal now wins, matching the codex twin.
- **`IScorer.Applies` reaches an LLM judge's own predicate.** `((IScorer)judge).Applies(ctx)` returned true for
  every `LlmScorerBase` subclass regardless of its override, because the default interface implementation
  answered. It now returns the subclass's answer, and a *throwing* predicate propagates out of
  `EvaluateAsync` instead of being logged and skipped fail-open. **Persisted scores and token spend are
  unchanged** — `ScoreAsync` always re-checked the gate as its first line, so no judge ever spent a token it
  shouldn't have.
- **`InMemoryVectorStore` top-k is deterministic on tied scores.** Equal-scoring entries came back in
  hash-bucket order, which .NET randomizes per process — so the same store and query returned a different
  order run to run, and with more ties than `k` an arbitrary member was dropped. Ties now order by id.
  Strictly-better scores never move; the SQL-backed vector stores are unchanged, so the cross-backend contract
  remains "unspecified", now stated per backend.
- **A paused job can be cancelled.** `CancelAsync` returned false for a `Paused` job and left it paused, so the
  only route was resume-then-cancel — and a resumed job is Pending, i.e. claimable, so a runner polling that
  lane between the two calls could claim it and the cancel degraded to a cooperative flag on a now-running job.
  Paused → `Cancelled` now happens in one call on all three backends, never briefly claimable.
  `RequestCancelAsync` is unchanged and still refuses a paused job.
- **`Lyntai.Generation` (EXPERIMENTAL): a non-positive size hint falls back to the configured default.**
  `"0x0"`, `"512x0"` and friends were forwarded verbatim to the Automatic1111 WebUI, which errored — while the
  method's own documentation promised the fallback and the sibling local-engine parser already did it. A
  caller relying on a non-positive size to *fail* a render now gets a 512x512 image. A usable hint still
  reaches the WebUI unclamped.

### Changed — the rest of the backlog sweep (2026-08-05)

Same the deferred-SemVer-strictness rule disclosure rule: each names what a caller observes.

- **A media run where nothing substantive failed now reports what the backends actually said.** Before, if
  every candidate returned a blameless verdict, `GenerationRouter.GenerateAsync` returned a synthetic
  `NotConfigured` / "every capable backend reported it is not configured" — inaccurate for a run in which
  every candidate actually said `Unsupported`, and it discarded the backends' own words. Now the first
  blameless result carrying a reason is returned verbatim, with its own verdict. **A real failure still always
  wins** — that guard is untouched. Affects anyone switching on the router's verdict or displaying its detail,
  notably the generation agent tools and the durable-render job's failure message.
- **`ContextWindowExceeded` from a media backend no longer benches it.** It now translates to
  `GenerationVerdict.Unsupported` (Advance) rather than `Failed` (PenalizeAndAdvance), so a few oversized
  prompts in a row stop counting toward the dead-host threshold and stop routing unrelated later requests
  away from a perfectly healthy backend. Nothing is lost from the report: "your prompt is too long" is still
  the run's stated reason, now carried by the blameless slot above. **These two are one change in two halves**
  — the mapping is only safe because the reporting slot landed first.
- **A curated-memory update that would collide is refused.** Re-categorising an entry onto a
  `(kind, content, taskKey, scope)` another entry already holds used to succeed and silently mint the
  duplicate that `AddAsync(dedup: true)` promises cannot exist — after which dedup kept returning the *other*
  row's id. It now returns `false` and writes nothing. `false` already meant "no row updated"; it now also
  means "refused", and `GetAsync(id)` distinguishes them. Best-effort under concurrent writers, like
  `AddAsync`'s own dedup check.
- **`AsChatClient()` throws `LlmVerdictException`** (below) instead of a bare `InvalidOperationException`. It
  **derives from** `InvalidOperationException` and the message text is byte-identical, so `catch` clauses and
  message parsing both keep working. **One residual break, disclosed rather than discovered:** an exact-type
  check (`ex.GetType() == typeof(InvalidOperationException)`) no longer matches.
- **`CodexAgentSession` honours `ResumeToken`.** It previously refused with a single
  `SessionEnded(Unsupported)` and no spawn, because guessing codex's resume shape would have been read as a
  prompt and billed a turn. The shape is now measured against the real CLI
  (`codex exec resume <SESSION_ID> … -`), so a multi-turn agent conversation survives on both CLI backends.

### Added — small surface, from the same pass (2026-08-05)

- **`Lyntai.Llm.LlmVerdictException`** — carries the `LlmVerdict` on the seams that must throw rather than
  return an `LlmReply`. It lives in Core beside the taxonomy it carries, not in the bridge that first needed
  it, so the next seam that has to throw does not mint a second near-identical type. `LlmVerdict.NotConfigured`
  exists so a host can offer *setup* instead of reporting an error; through the `Microsoft.Extensions.AI`
  bridge that was previously recoverable only by string-parsing an exception message.



- **`ChatResult.Usage`** — `ChatOrchestrator` was discarding `ToolLoopResult.Usage` because the result type had
  nowhere to put it, so a two-gate chat could not be metered.
- **`StructureScorer.FormatKey`** — the `ScoreContext.Extra` key the scorer reads, published as a constant the
  way `OutcomeScorer.ErrorKey` already was, so a caller stops hardcoding `"format"`. Same value; no behaviour
  change.
- **`JobSpec.DefaultMaxAttempts`** — the retry default was the literal `3` hand-copied into all three job
  stores, free to drift.
- **`FalQueueOptions.CancelSegment`** (EXPERIMENTAL package) — the one URL segment that was a hardcoded literal
  while its siblings were settable. Default `"cancel"`, so every existing host calls the identical endpoint.
  It matters because cancel is the call that stops a render already costing money, on a backend whose wire
  format is documented-not-measured.

### Documentation (2026-08-05)

No API changed. These were all sentences a consumer or a maintainer would have acted on:

- **The MCP tool host is documented as what it is.** Four shipped XML docs and several README passages still
  said it runs on Kestrel/ASP.NET Core; it has run on `System.Net.HttpListener` since 2.0.1, and the README
  contradicted itself within one page.
- **Sibling application names are gone from the shipped XML docs** — `IPromptComposer` described "the Sonora
  pattern", and two other types named siblings, all of which shipped in the NuGet `.xml` and appeared in
  consumer IntelliSense. Each now states the pattern instead of naming a stranger's app.
- **`LlmVerdict.Unsupported` appears in the taxonomy lists a consumer reads.** It surfaces with no fallback
  and no host penalty, and was missing from `ILlmRouter`'s summary, `LlmVerdict`'s own list, and the internal
  routing table that is meant to be kept in sync with them.
- **The cross-backend memory-recall guarantee is stated correctly.** `IMemoryStore.RecallAsync` and
  `ICuratedMemoryStore.SearchAsync` asserted a guarantee their own next sentence contradicted; it holds for a
  **single-token** query, and a multi-token query is per-token on SQLite and contiguous-substring elsewhere.
- **`IGenerationStreamProvider` says that nothing implements it.** The seam is designed, not exercised: no
  backend implements it and no router path consumes it, so a backend advertising streaming delivery is
  unreachable. Its chunk shape is modelled on the LLM contract rather than measured against a real TTS wire
  format, and the first real backend may reshape it.
- Also corrected: `Automatic1111Provider` renders with whatever checkpoint the WebUI has loaded and does not
  honour a pinned model; the SQLite migration runner's description of its own tag dispatch; `GenerationRouter`
  documenting that the per-verdict policy governs the inline path only; the streamed CLI path having no
  absolute backstop; and a `Paused` job not being cancellable.

### Tooling (2026-08-05)

- **`new-migration` scaffolds the `[Tags(...)]` attribute** — with a placeholder that deliberately does not
  compile until the feature is named. An **untagged** migration is run by FluentMigrator under *every* feature
  set, so a domain the app disabled would still land its table and nothing would report it. A reflection test
  now asserts every migration carries its feature tag plus `StorageFeatures.AllTag`.
- **Nine live-integration tests stopped reporting PASS while asserting nothing** — their documented skip
  mechanism was never wired, so they ran and passed with no endpoint. They now skip honestly. A `SmokeTests`
  class whose entire body was `Assert.True(true)` under the name `SolutionBuilds` was removed; the build gate
  proves that claim.
- A process-wide catch-all error matcher registered by one test could answer for any concurrently running
  test that classified an error — a rare cross-collection flake, now narrowed to a per-test sentinel.

## 2.2.0 — 2026-08-05

### Added
- **`CodexAgentSession` — the agent-session shape is no longer claude-only.** `AddCodexCliAgentSession()`
  registers an `IAgentSession` that drives `codex exec --json` and streams the agent's **tool steps**, so an
  app that shows tool activity can offer both CLI backends through one shape instead of hand-parsing codex's
  JSONL. Both `Add*CliAgentSession` extensions now also register **keyed** by provider id
  (`GetRequiredKeyedService<IAgentSession>("codex-cli")` / `"claude-cli"`), so registering both no longer
  makes the unkeyed resolve depend on registration order.
  **Read the honesty note before adopting** (`docs/DECISIONS.md` — the honest-subset agent-session call): the message/usage/terminal half of
  the mapping is MEASURED against codex-cli 0.146.0, the **tool-step half is INFERRED** — the measured run
  used no tools. It is written shape-driven, which bounds the cost of a wrong guess to two things: **no
  payload is invented or dropped** (a tool step carries codex's own item-type name and its raw item object,
  nothing renamed or normalised) and **every uncertainty stays in the tool-step half**. It does NOT guarantee
  the right KIND of event — the tool arm is reached by elimination against three names, so a non-tool item we
  don't recognise arrives as a fabricated `ToolCall`. Treat a tool step's **kind as provisional, its payload
  as reliable**, and switch on `ToolCall.Name`. Not
  emitted, because codex has no analogue: `UsageLive`, `SessionEnded.Subtype`, `UsageFinal.Model`, and
  token-level text deltas (a `TextDelta` is one whole assistant message). `ResumeToken` is **refused** with
  `LlmVerdict.Unsupported` and no spawn rather than guessed — `codex [OPTIONS] [PROMPT]` reads an unrecognized
  subcommand as a prompt, so a wrong guess would silently spend a turn; `DisallowedTools` is logged as
  unhonoured (codex's gate is the sandbox); `SystemPrompt` travels as a leading block of the prompt.
  Internally both codex paths now build argv from one source, so `--skip-git-repo-check` — the flag whose
  absence works in a dev git repo and breaks in a shipped bundle — cannot go missing from one of them.
- **Provider lifetime as a library seam (`Lyntai.Inference`)** — for the app whose backend configuration is
  owned **outside** the deployment (an end user, or a store the process polls), where several configurations
  of one backend are live at once and any of them can change mid-render. `IProviderPool<TProvider>` takes a
  `ProviderKey` and a factory and hands back the instance for that configuration; `BoundedProviderPool` (the
  default, LRU + idle bounds) reuses while the key is unchanged, `TransientProviderPool` never reuses, and the
  interface is the BYO seam for anything else. **Which one is registered is the only thing that decides
  reuse** — `b.UseProviderPool()` / `b.UseTransientProviders()` at startup, with no edit at any call site.
  A replaced entry is **retired, never disposed**: in-flight calls hold their own reference and finish
  normally, because without leases a pool cannot know when the last of them is done. See
  `docs/DECISIONS.md` — the configuration-keyed provider lifetime.
- **`ProviderKey` and its builder** — the pool's connection string, and the unit reuse, cooldown and
  admission are all keyed on. Every contribution is **named** (`ProviderKey.For(id).With("baseUrl", …)
  .WithSecret("apiKey", …).Build()`), so a forgotten member is visible in review rather than inferred;
  `WithSecret` folds in a digest and never retains the value, and the key's string form carries no secret
  material.
- **Router factories — `IGenerationRouterFactory` and `ILlmRouterFactory`** — one injected thing that
  composes a fully-governed router over the provider set a **caller** chooses, resolving each registration
  through the pool. The long-lived bookkeeping (dead-host tracker, rate limiter, usage ledger, admission
  table) stays a shared singleton across every router they hand out, which is precisely what per-call
  hand-construction throws away: a consumer that rebuilds its tracker with its router can never bench a
  failing backend. Both are registered by `AddLyntai`; the container-composed path is unchanged.
- **Cooldown and admission keyed on the CONFIGURATION, not the provider id.** Both routers take an optional
  `Func<TProvider, ProviderKey?> configuration` delegate (the factories bind it to `pool.TryGetKey`). Without
  it, behaviour is exactly as before — `p => p.Id`. With it, one tenant exhausting its quota no longer benches
  every other tenant sharing that backend, while two consumers of the same downed self-hosted host do share a
  bench.
- **`IProviderAdmission` / `ProviderAdmission` / `b.ConfigureProviderAdmission(…)`** — bounds how many calls
  may run against one configuration at a time, for a locally-run engine where simultaneous renders contend
  for a CPU or GPU. The shipped table bounds one PROCESS; the interface is the seam for a host that has to
  bound a shared engine across several (a distributed lock or lease service behind the same
  `EnterAsync`) — the routers and both factories take the interface, so nothing above it changes.
  Limits are declared per **slot** and enforced per **key**. Applied by the routers rather than by a decorator
  around a provider, because a wrapper implementing only the base seam erases the optional capability
  interfaces the generation router type-tests — which would silently stop every queued render from routing.
  Completion paths only: streams are deliberately not gated, since a stream would hold its permit for the
  whole response.
- **`IProviderIdentity`** — the `string Id { get; }` both `ILlmProvider` and `IGenerationProvider` already
  declared, now a shared base interface so the pool can be one generic type over either seam. **Both
  interfaces keep their own `Id` declaration** (as `new`), so this is binary-compatible for CALLERS as well
  as for implementors: adding a base interface is safe, but removing the member from the derived interface
  would throw `MissingMethodException` in every pre-compiled consumer that reads `provider.Id`, since member
  resolution does not walk base interfaces. The only caveat is source-level and rare — a consumer that
  implemented `Id` *explicitly* (`string ILlmProvider.Id => …`) must now also implement
  `IProviderIdentity.Id`; implicit implementation is unaffected.
- **Call-site verdict predicates — `verdict.IsOk()` and `verdict.IsTransient()`** (`LlmVerdictExtensions`).
  They hang off `LlmVerdict` itself, not off `LlmReply`, so the five released types that carry a verdict
  (`LlmReply`, `LlmChunk`, `SessionEnded`, `AgentSessionResult`, `ToolLoopResult`) share one definition.
  Deliberately **categories, not one method per member**: the enum grows (`NotConfigured` was appended after
  the 1.0 freeze), so an `IsRateLimited`/`IsRefused`/… set would make every future verdict a public-surface
  addition and leave the newest one as the only member without a helper — while `verdict == LlmVerdict.RateLimited`
  already expresses a single member perfectly. `IsTransient()` answers "may the SAME request succeed later?"
  — true for `Failed`/`Timeout`/`RateLimited`, false for everything terminal as sent (and for an unknown
  value, so an unrecognized verdict can never provoke a retry loop). **Known over-report, documented on the
  method:** `Failed` is also the classifier's catch-all, so an unrecognized PERMANENT error (a 400 whose body
  matches no pattern) reads transient. Kept deliberately — `RoutingPolicy.Retry` already re-sends to the same
  candidate only for `Failed`/`Timeout`, and a call-site predicate contradicting the router's own retry rule
  would be worse. Treat it as "worth one BOUNDED attempt", not as a licence to loop. See
  `docs/DECISIONS.md` — the category-predicate rule.
- **`CuratedMemory.MetadataValue(key)`** — the null-safe read of the curated-memory metadata map, which is
  `null` on every entry written without any, so `entry.Metadata!["source"]` both throws on a missing key and
  NREs on the common case. Generic on purpose: CMEM6 retired the purpose-built `Source`/`Title` columns into
  one arbitrary map so a new payload field needs no schema or API change, and a typed accessor per key would
  re-privilege the same handful of names one layer up.
- **`AddMcpTools(params ITool[])`** — an inline overload beside the existing sequence one, for a hand-picked
  subset of a server's toolset or a BYO `ITool` alongside them. The sequence overload remains the one
  `McpToolset.FromClientAsync`'s result flows into, and its documentation now states the two-step
  connect-then-adapt shape as intentional: connecting an MCP client is async and its lifetime outlives
  registration, so the app owns the client and hands Lyntai only the adapted tools.
- **Member and type documentation** on surface the 1.0 review found bare: `ExtensionsAiProvider`'s
  constructor parameters and its `IsAvailable`/`SupportsToolCalls` (why both are unconditionally true),
  `LyntaiChatClientExtensions` (which direction of the MEAI bridge it is), `McpBuilderExtensions`, and
  `ClaudeCliProvider.ProviderId`.
- **`MigrationRunnerService.MigrateUpAsync(…, CancellationToken)`** on both storage backends — the awaitable
  twin an app owning its schema (`SchemaMigration.None`) calls from an async startup path, instead of a
  `GetAwaiter().GetResult()`. **Read what it promises before reaching for it**, because FluentMigrator's
  runner is synchronous and takes no token: the migration runs **inline on the calling thread** (no
  `Task.Run` — that would occupy a pool thread for the whole migration *and* still be uncancellable), and
  the token is honoured at the only two points that exist — **before any work** (a cancelled token leaves
  the SQLite file uncreated / never dials the Postgres connection string) and **between feature passes**.
  Under the default `StorageFeature.All` there is exactly one pass, so there it means "before starting"
  only. A pass in flight cannot be cancelled. See `docs/DECISIONS.md` — the honest `MigrateUpAsync` scope.
- **`b.AddSemanticMemory(…)`** — the wiring seam for semantic recall, so an app enabling it composes with
  builder calls instead of hand-constructing a vector store, a connection factory and an embedder. Overloads
  mirror `AddEmbeddings` (instance / factory / by type), plus a no-argument one for when the embedder arrives
  from elsewhere (`AddOpenAiCompatibleEmbedder`, or a host registration made before `AddLyntai`). Its real
  value is that it **states the intent**: semantic memory was previously enabled purely as a side effect of
  an `IEmbedder` being registered, so forgetting one registered no `ISemanticMemory` at all and every recall
  path skipped it in silence. `AddLyntai` now throws at composition instead. Everything stays substitutable —
  the vector store and `ISemanticMemory` are still `TryAdd`-registered, so a host's own registration wins,
  and the concrete stores stay public for the hand-wired path. Persist the vectors with the existing
  `UseSqliteVectorStore()` / `UsePostgresVectorStore()`; `UseSqliteVectorStore`'s documentation now names the
  non-obvious prerequisite that `lyntai_vector` ships under `StorageFeature.Governance`. See
  `docs/DECISIONS.md` — the named semantic-memory registration.

### Fixed
- **A capability gap no longer benches a healthy media backend.** `GenerationVerdictClassifier` translated
  `LlmVerdict.Unsupported` — "this backend cannot do THIS request" — into `GenerationVerdict.Failed`, even
  though `GenerationVerdict.Unsupported` exists and means the same thing. Since `GenerationRoutingPolicy` maps
  `Failed` to `PenalizeAndAdvance` and `Unsupported` to `Advance`, a capability gap counted toward the
  dead-host threshold, and a few of them in a row put a perfectly healthy backend on cooldown. **Who is
  affected:** anyone whose media backend reports a capability gap through the shared corpus — a
  consumer-registered `LlmVerdictClassifier.AddErrorTextMatcher` returning `Unsupported`, or an exception that
  classifies into it. **What you observe:** such a result now carries `GenerationVerdict.Unsupported` instead
  of `GenerationVerdict.Failed`, so routing advances without blame — and, consistently with every other
  blameless verdict, `GenerationRouter` no longer reports it as the run's failure reason when a real failure
  also occurred. A `switch` on `GenerationVerdict.Failed` that was catching these needs an `Unsupported` arm.
  **Read this before choosing the version to release it in.** This is a `Lyntai.Core` type, so it carries the
  full SemVer promise rather than the `Lyntai.Generation` experimental carve-out — and it is precisely the shape
  `docs/DECISIONS.md` — the deferred-SemVer-strictness rule declines to license in a minor: *"Does NOT: silent behavior changes … or anything
  a consumer can't detect at compile time. Those stay major-bump material regardless."* No API member changed,
  so nothing here breaks a build; a consumer's `switch` on `GenerationVerdict.Failed` keeps compiling and simply
  stops matching these results. **Treat it as major-bump material** — it is recorded under `## Unreleased`,
  which fixes no version, so whoever cuts the release makes that call deliberately.
  `LlmVerdict.ContextWindowExceeded` still collapses to `Failed`, now deliberately and with its reason written
  down — **at a stated price**: `Failed` means `PenalizeAndAdvance`, so repeated oversized prompts can still
  bench a healthy backend, and the LLM domain maps that verdict to `Advance`, so the two now disagree about it.
  Keeping it reportable was judged worth that, because the alternative silently loses "your prompt is too long"
  — the one message a caller can act on. The remedy needs a router change and is filed as `TASKS.md` Part 40.
  The catch-all that hid all this is gone: every `LlmVerdict` member has its own arm, and a test fails until a
  newly added one has both a translation and an arm. See `docs/DECISIONS.md` — the one-arm-per-verdict translation rule.
- **The HTTP generation backends now have the per-call deadline their infinite `HttpClient` timeout was already
  resting on** (`TASKS.md` GEN11). 2.1.0's `Add*` shims register a client with `Timeout.InfiniteTimeSpan`
  because a render routinely outlives the 100-second default — but no deadline existed to take over:
  `GenerationRequest.TimeoutSeconds` was on the contract and **read by nothing**, so a backend that accepted the
  connection and then stalled hung until the caller's token fired, and a background render with no cancel waited
  forever. Unbounded and silent is worse than the cut-off it replaced. Each of `OpenAiImageOptions`,
  `Automatic1111Options`, `ComfyUiOptions` and `FalQueueOptions` now carries a **`Timeout`** — 10 minutes for the
  inline render backends, 2 minutes for the queue ones — overridden per call by `GenerationRequest.TimeoutSeconds`
  where a request exists, and opted out of with `Timeout.InfiniteTimeSpan`. A fired deadline is a
  **`GenerationVerdict.Timeout` result, not a throw** (these backends are contractually fail-safe), while the
  caller's own cancellation still propagates as `OperationCanceledException` — the two are told apart by the
  caller's token, the same discriminator `OpenAiCompatibleProvider` uses on the LLM side. A BYO client's own
  `HttpClient.Timeout` now also surfaces as that verdict instead of escaping as `TaskCanceledException`.
- **What a deadline means for the queue backends is now stated rather than assumed.** For `FalQueueProvider` and
  `ComfyUiProvider` it bounds **one HTTP call** — submit, status, fetch, cancel — never the render, which
  outlives every individual call and is polled across job re-dispatches and process restarts by
  `GenerationRenderJobHandler`; bounding the whole operation is the job's retry budget to do, not the provider's.
  Consequently a timed-out **status poll reports the operation as still `Running`**: no answer is not a failed
  render, and reading it as terminal would abandon a submitted (and billed) generation. A timed-out **submit**
  fails with a detail saying the request may still have been enqueued.
- Probes (`OpenAiImageProvider`, `Automatic1111Provider`, `ComfyUiProvider`) are bounded by the same option — with
  the shim's infinite client they could otherwise stall indefinitely against a host that accepts connections.
- **A submission that gets no answer no longer causes a second, paid submission elsewhere.** `QueuedOperation`
  gained an additive **`Inconclusive`** flag for the one case the `Failed` status cannot express: *the backend
  never answered, so nobody knows whether it took the work*. `GenerationRouter.SubmitAsync` now **surfaces** such a
  submission — carrying the provider id, so the caller learns who might hold it — instead of advancing to the next
  candidate, which would buy the same render twice; and it does not count it against dead-host cooldown, because
  no answer is no evidence of ill health. The status stays `Failed`, so every existing status check behaves
  exactly as before. `GenerationRenderJobHandler` fails such a job with the backend **named** and says it is
  deliberately not retried, since a duplicate submission is a duplicate charge. This is the same reasoning that
  makes a timed-out poll report `Running`, applied to the call that commits the money.
- **The agent tool no longer invites the retry the router just refused.** `generate_submit` reported a failure
  with the operation detail alone, dropping the `ProviderId` — and a model's default reaction to a tool error is
  to call the tool again, which re-submits work a backend may already be billing for. That path has no human in
  it, so it is the one that mattered most. An inconclusive submission now returns an observation that *instructs*:
  it names the backend, says plainly not to retry and why, points at `generate_status` as the alternative, and
  carries an `inconclusive: true` flag so a host can branch without parsing prose.
- Telemetry distinguishes the two: `RecordSubmission` tags an inconclusive submit `error.type = "Inconclusive"`
  (plus `lyntai.generation.inconclusive` on the span) rather than lumping it in with `"Failed"`. Same status, but
  not the same incident — an operator investigating a possible double charge needs something to search on.

### Changed
- **A Governance-backed `Use*` helper now fails at WIRING time when `StorageFeature.Governance` is toggled
  off**, instead of registering a store over a table that was never created. `lyntai_response_cache`,
  `lyntai_usage` and `lyntai_vector` all ship in the one Governance migration, so
  `UseSqliteResponseCache` / `UseSqliteUsageTracking` / `UseSqliteVectorStore` (and the two Postgres
  equivalents) were the only calls that could break `Use*Storage`'s own stated rule — a disabled domain is
  simply unresolvable, and that unresolvability *is* the startup signal. **What you observe:** if you call
  `UseSqliteStorage(path, StorageFeature.Memory)` and then `UseSqliteVectorStore()`, you now get an
  `InvalidOperationException` at `AddLyntai` naming the offending call and the feature to add, where you
  previously got a container that built cleanly and threw "no such table: lyntai_vector" at the first
  recall. The check is order-independent (either call may come first) and fires only on a configuration
  that was already broken — the default `StorageFeature.All` includes Governance, so existing wiring is
  untouched. It also applies **only where Lyntai owns the schema**: under `SchemaMigration.None` or an
  app-supplied `IDbConnectionFactory` no migration was going to run, the feature set never decided which
  tables exist, and adding `StorageFeature.Governance` would create nothing — so those wirings are left
  alone. `UsePostgresVectorStore` is deliberately exempt too: `PostgresVectorStore` creates its own schema
  lazily, so it works with or without the Governance migration.
  - **Two ordering consequences, now written down** — clarifications of what the guard already does, not
    behaviour changes. (1) The check is evaluated **eagerly**, at each `Use*` call, against the last feature
    selection registered *so far*, so `UseSqliteStorage(a, Memory)` → `UseSqliteVectorStore()` →
    `UseSqliteStorage(b, All)` throws at the middle call even though the FINAL selection is valid — state
    the feature set once, or widen it before the helper. (2) A **BYO-factory call made last stands the guard
    down for the whole wiring**: `UseSqliteStorage(path, …, SchemaMigration.OnStartup)` followed by
    `UseSqliteStorage(factory, …)` skips the check entirely, because the app supplied the factory last and
    therefore owns the schema. Both follow one rule — the guard follows the selection, and the last selection
    decides — but each is reachable by reordering two lines you thought were independent.
- **`AddClaudeCliAgentSession` now takes `environment`, so a portable install's `CLAUDE_CONFIG_DIR` reaches
  agent turns too.** `AddClaudeCliProvider`, `AddCodexCliProvider` and `AddCodexCliAgentSession` all already
  had it; the Claude agent session was the only one of the four without, and its sibling's docs instruct a
  host to "pass the same value to both". **What you observe:** a host that did exactly that had the variable
  honoured for completions and **silently dropped** for agent turns — so the portable CLI read and mutated
  the machine-wide install's state, which is the one thing a portable install exists to avoid. Added as a
  trailing optional parameter on both `AddClaudeCliAgentSession` and the `ClaudeAgentSession` constructor:
  source-compatible (existing calls compile and behave identically), but **not binary-compatible** for a
  pre-compiled caller of the old signature, exactly as with the router constructor parameters below.
- **`BoundedProviderPool`'s per-call idle sweep no longer allocates.** `ProviderPoolOptions.IdleTimeout` is
  set by default, so the sweep ran inside the pool's lock on every `GetOrAdd` and materialised a list whether
  or not anything was actually idle; it now scans over the dictionary's struct enumerator and allocates only
  when there is something to evict. LRU overflow eviction likewise finds its victim by a linear minimum scan
  rather than sorting every entry to take one of them. Behaviour — including which entry is evicted — is
  identical.
- **An unconfigured LLM backend is skipped, not benched — `LlmVerdict.NotConfigured`.** When an
  OpenAI-compatible endpoint answers 401/403 to a call that carried **no** credentials,
  `OpenAiCompatibleProvider` now reports the new `LlmVerdict.NotConfigured` instead of `AuthFailed`, and the
  default `RoutingPolicy` maps it to `FallbackAction.Advance`. **What you observe:** a candidate you listed
  but never configured is skipped with no cooldown and no dead-host penalty, where it previously benched that
  provider for the whole cooldown window on every first attempt; when everything is unconfigured, the
  surfaced verdict now says so, which a host can turn into a setup prompt. A key that WAS supplied and got
  rejected still reports `AuthFailed` and still cools the host — the two cases were indistinguishable before.
  It is deliberately not "a key is required": a locally-run OpenAI-compatible server (LM Studio, vLLM,
  Ollama) legitimately needs none, so only the server *demanding* one makes a missing key a configuration
  gap. This closes the asymmetry with the generation domain, which already drew the same distinction
  (`GenerationVerdict.NotConfigured`, 2.0.1); both domains now answer the same situation the same way.
  Also exposed as `LlmVerdictClassifier.FromHttpFailure(status, body, hasCredentials)` for a custom provider,
  and `GenerationVerdictClassifier` no longer flattens a `NotConfigured` from the shared corpus to `Failed`.
  - **If you switch on `LlmVerdict`:** the enum gained a member (appended last, so existing members keep
    their numeric values — binary-compatible, and a compiled consumer keeps working). A **non-exhaustive
    `switch` expression** over `LlmVerdict` will now raise **CS8509** in your build — a warning, not an
    error. Code that treated the old `AuthFailed` as "check your API key" should handle `NotConfigured` as
    "no API key is set" rather than falling into its default branch.
  - **A blameless verdict no longer masks a real failure in the reported reply.** Introducing a verdict that
    advances without blame exposed a second-order bug: `LlmRouter` remembered the last failure
    unconditionally, so for candidates `[a host that is down → Failed, one you never configured →
    NotConfigured]` you were told **"not configured"** and sent to set up a key while the backend you *had*
    configured was the actual problem. `NotConfigured` and `Unsupported` are now remembered separately on
    both the streaming and non-streaming paths and reported only when there was no real failure at all —
    the guard `GenerationRouter` already had. **Unchanged:** which substantive failure wins (still the last
    one attempted), and `ContextWindowExceeded` still surfaces normally — "your prompt is too big" is a real
    answer. When every candidate is unconfigured you still get `NotConfigured`, not a generic error.
  - **`HttpEmbedder` deliberately unchanged in behaviour:** an embedding call has no verdict and no
    fallback — it throws — so there is nothing for it to route around. Its 401 message now says
    `(not configured: no ApiKey)` when no key was supplied, so a host can tell setup from a rejected key.
    Message only; the exception type is still `HttpRequestException`.
- `LlmRouter` and `GenerationRouter` gained two **optional** trailing constructor parameters (`configuration`,
  `admission`). Source-compatible — existing constructions compile and behave identically — but **not binary
  compatible**: a pre-compiled consumer calling the old constructor gets `MissingMethodException` until it
  recompiles against this version. Nothing else changes for an app that configures its backends at startup;
  the routers `AddLyntai` builds still pass neither.

## 2.1.0 — 2026-08-04

### Added
- **Named factories for `GenerationInput`** — `GenerationInput.Init(bytes, "image/png")`, `.FirstFrame(…)`,
  `.Reference(…)`, `.Voice(…)`, and `.From(role, …)` for a role a backend documents itself, each with a
  `System.Uri` overload. The positional constructor is a **silent-misbinding trap**: three of its four slots are
  strings and `Role` is last, so `new GenerationInput(GenerationInputRoles.Init, bytes, "image/png")` compiles,
  binds `"init"` to the media type and leaves `Role` null — an img2img request then degrades to text-to-image
  with **no error anywhere**, the source image simply ignored. The factories make the role impossible to omit.
  Purely additive; the constructor is unchanged. See `docs/DECISIONS.md` — the named-factories rule, which also records why
  `GenerationArtifact` was checked and deliberately left alone.
- **Per-backend `Add*` shims for `Lyntai.Generation`** — `AddOpenAiImageProvider`, `AddAutomatic1111Provider`,
  `AddComfyUiProvider`, `AddFalProvider` and `AddLocalDiffusionProvider`, the media counterpart of
  `AddOpenAiProvider()` / `AddOllamaProvider()`. Every backend previously had to be hand-constructed with its own
  `Func<HttpClient>`. BYO stays optional on all of them; omit it and Lyntai registers a named client with an
  **infinite** `HttpClient` timeout so the per-call deadline owns cancellation (a render routinely outlives the
  100-second default). `GenerationProviderBuilderExtensions.HttpClientName(id)` is public so a host can decorate
  the same client without abandoning the shim.

### Fixed
- **A BYO `HttpClient` handed to a generation backend is no longer disposed by Lyntai.** The backends did
  `using var http = httpFactory()`, so the natural BYO lambda `_ => _myClient` worked for the first render and
  threw `ObjectDisposedException` on the **second**. BYO now means what it means on the LLM side: the host owns
  the lifetime. See `docs/DECISIONS.md` — the BYO-lifetime rule.

### Changed — `Lyntai.Generation` only (EXPERIMENTAL; source-compatible)
- `OpenAiImageProvider`, `Automatic1111Provider`, `ComfyUiProvider` and `FalQueueProvider` take a third
  `bool disposeHttpClient = true` constructor parameter. Defaulted to the previous behaviour, so existing
  hand-constructions compile and behave identically; it is **binary**-breaking for a pre-compiled caller, which
  the `Lyntai.Generation.*` experimental carve-out permits.
- `Lyntai.Generation` now depends on `Microsoft.Extensions.Http` (managed, on the runtime's own version band).
  The package is not in the `Lyntai` bundle, so the one-line install's closure is unchanged.

### Tooling
- **`consumer-smoke` was testing STALE packages** and now isn't. It packs under a fixed throwaway version, and
  NuGet never re-extracts a version already in the global cache — so after the first run ever, every later run
  restored that run's copies and reported success about code it had never compiled against. It now evicts
  `<global-packages>/lyntai.*/<version>` after packing; the first eviction removed **9** stale packages. The
  smoke app also now references `Lyntai.Generation` — the package a consumer is most likely to meet on its own,
  and the only one carrying a dependency the bundle never resolves.

## 2.0.1 — the generation platform + a coherent package graph (2026-08-04)

### Breaking — package graph only; **no namespace, type or API changed**
Every move below is a one-line `PackageReference` edit. No `using`, type name or `Add*` extension changes,
because the restructure was designed around keeping namespaces fixed.

| Was | Now |
|---|---|
| `Lyntai.Providers.ClaudeCli` / `.CodexCli` / `.OpenAiCompatible` | `Lyntai.Providers.Default` |
| `Lyntai.Generation` | `Lyntai.Core` (drop the reference — you already have Core) |
| `Lyntai.Generation.Http` | `Lyntai.Providers.Default` |
| a typical app's whole set | **`Lyntai`** (new metapackage) |

- **`Lyntai.Generation` and `Lyntai.Generation.Http` are gone as packages** — folded into `Lyntai.Core` and
  `Lyntai.Providers.Default` respectively. Both had **zero** external dependencies, so their boundaries
  isolated nothing (`docs/DECISIONS.md` — the dependency-footprint package split). Verified as an exact union: the merged API baselines gained
  precisely the lines the deleted ones held, with zero removals, and all tests pass unedited.
- **New `Lyntai` metapackage** — `dotnet add package Lyntai` gets Core + the dependency-free default backends
  + in-memory storage. It ships no assembly. Anything costly stays an explicit opt-in: `Storage.Sqlite` (native
  binary), `Providers.Local` (LLamaSharp), `Tools.Mcp*` (MEAI/ASP.NET Core), `Secrets.Dpapi` (Windows-only).
  This is deliberately how "most consumers use X" is served — **not** by adding X's dependencies to the
  mandatory package.
- **`Lyntai.Providers.ClaudeCli`, `Lyntai.Providers.CodexCli` and `Lyntai.Providers.OpenAiCompatible` are
  merged into `Lyntai.Providers.Default`.** Packages are now split by **dependency footprint, not by vendor**
  (`docs/DECISIONS.md` — the dependency-footprint package split): those three need nothing beyond Core and managed `Microsoft.Extensions.Http`, so
  bundling them costs a consumer nothing and removes two ids plus their release ceremony. Everything that
  drags something stays separate — `Providers.Local` (LLamaSharp + native backend), `Storage.Sqlite` (native
  SQLite binary), `Tools.Mcp.Hosting` (ASP.NET Core), `Secrets.Dpapi` (Windows-only), `Providers.ExtensionsAi`
  (MEAI) — because a console app wanting the `claude` CLI must not acquire llama.cpp to get it.
  **Migration is one line:** replace those `PackageReference`s with `Lyntai.Providers.Default`. **No code
  changes** — the namespaces (`Lyntai.Providers.ClaudeCli`, `.CodexCli`, `.OpenAiCompatible`) are unchanged, so
  every `using`, type name and `Add*` extension still resolves. The three old ids stop receiving updates at
  1.2.2.

- **The `Lyntai` bundle now includes `Lyntai.Providers.ExtensionsAi`** — the MEAI bridge in both directions
  (`IChatClient` → provider, and `AsChatClient()` back) on the one-line install. It is free: MCP already pins
  `Microsoft.Extensions.AI.Abstractions`, so the bundle's third-party closure is unchanged at 15 packages (only a
  version unification), for 38 KB of managed code that trimming removes entirely.
- **NEW PACKAGE `Lyntai.Generation`** — the five media backends move out of `Lyntai.Providers.Default` into
  their own package, and their namespaces are corrected to `Lyntai.Generation.Providers`. The old names were
  wrong: `Lyntai.Generation.Http` contained `LocalDiffusionProvider`, a *subprocess* backend, whose own namespace
  `Lyntai.Generation.Local` read as the unrelated package `Lyntai.Providers.Local` (GGUF inference). The
  generation *contracts* stay in Core; this is the backend set, and it has **zero third-party dependencies**.
  `dotnet add package Lyntai.Generation` pulls Core with it. **It is deliberately NOT in the `Lyntai` bundle** —
  an experimental domain most consumers don't use should not arrive with the one-line install (the bundle dependency budget). Justified by
  a new axis (`docs/DECISIONS.md` — the release-cadence package split): a split for release CADENCE, since media is where the growth is and
  every new backend would otherwise churn the package every chat consumer installs — 10 of `Providers.Default`'s
  26 public types were media. Done at 2.0.1 precisely because generation has never shipped, so the namespace
  change had zero consumers to protect; after this release the same fix would cost a major bump.
- **`Lyntai.Generation.*` ships EXPERIMENTAL, exempt from the SemVer promise** until GEN-VERIFY closes. The
  platform is complete and tested, but two backends were written from vendor docs with no key to call, one's argv
  is ported rather than measured, and `IGenerationStreamProvider` has no implementation yet — so its shape is
  expected to change on contact with reality. Marking it costs nothing; freezing it would force either a major
  bump for a fix we already anticipate or a known-wrong API left in place. Every other domain carries the full
  promise.
- **`node devtools/dev.mjs consumer-smoke`** — a repeatable RELEASE gate that packs every package to a scratch
  feed and then restores, builds and runs a fresh console app against them. Everything else tests the repo via
  project references; this is the only check that exercises what actually ships (nuspecs, dependency groups,
  symbol packages, the bundle restore). Run by hand once before this release it found two defects nothing else
  could — an empty symbol package on the new bundle, and an unconfigured backend reporting the wrong verdict.
  Deliberately not in `verify`: it is minutes, not seconds.
- **`node devtools/dev.mjs new-package <Lyntai.X>`** — scaffolds an adapter package (csproj + the conventional
  `Add*` builder entry point, which doubles as the API-gate anchor type) and registers it in all seven mechanical
  registries; the API baseline seeds on the next test run. Bundle membership is deliberately not automatic — that
  is a budgeted decision under the bundle dependency budget. Adding the next package is now one command plus writing the adapter.
- **Many small packages is now the settled shape, with tooling to match (`docs/DECISIONS.md` — the many-small-packages shape)** — a package
  as small as `Lyntai.Secrets.Dpapi` (8 KB) earns its id, because the cost of a package is its DEPENDENCY, not its
  size: merging a Windows-only 8 KB adapter into anything larger makes that larger thing unusable off Windows. So
  granularity stays, and the growth is paid for in tooling: `node devtools/dev.mjs check-packages` (now in
  `verify`) treats the filesystem as the source of truth and fails unless every packable project is registered in
  all nine places that must know about it — `packableProjects`, the solution, `ApiSurfaceTests` (both the list and
  the anchor map), the test project's references, a baseline file, the `docs/AOT.md` table and the README table —
  plus the reverse, so a deleted package leaves no orphan baseline or stale entry. The miss that matters most is
  silent: no `ApiSurfaceTests` entry means the package ships with **no public-API gate at all**.
- **A bundle membership POLICY, enforced (`docs/DECISIONS.md` — the bundle dependency budget)** — with the package count set to keep growing,
  what belongs in the one-line install is now a written rule plus a gate rather than a per-package argument. A
  package joins only if it adds no third-party dependency outside the `Microsoft.Extensions.*` band, or if it is
  near-universal and the cost is accepted explicitly and recorded; never if it carries a native payload or a
  platform-specific API. `node devtools/dev.mjs check-bundle` (now in `verify`) reads the bundle's resolved
  dependency closure and fails when anything unapproved appears — or when the allowlist goes stale. Also settled:
  ONE bundle, never a family of curated subsets (they multiply combinatorially and every one is an id that can
  never be unpublished — the burned-2.0.0 call).
- **Renamed the project behind the bundle `Lyntai.Meta` → `Lyntai.Bundle`** (the published id is unchanged and
  stays `Lyntai`). "Metapackage" is NuGet's term, but a project name is read by people deciding where code goes.
- **An unconfigured image backend is skipped, not benched** — `OpenAiImageProvider` guarded `BaseUrl` but not
  `ApiKey`, so with no key it made a live call, got a 401 and reported `AuthFailed`, which (with the new GEN5
  cooldown) benched the backend for the cooldown window on every first attempt. It now reports `NotConfigured` —
  routing skips the candidate blamelessly and a host can offer setup. The distinction lives in Core as
  `GenerationVerdictClassifier.FromHttpFailure(status, body, hasCredentials)`: an auth failure with nothing to
  authenticate WITH is a configuration gap, while a REJECTED key stays `AuthFailed`. It is not simply "require a
  key", because an OpenAI-compatible endpoint run locally (LM Studio, vLLM, Ollama) legitimately has none — only
  the server *demanding* one makes a missing key a config problem.
- **Honest trim/AOT metadata in `Lyntai.Providers.Default`** — three generation backends (`OpenAiImageProvider`,
  `Automatic1111Provider`, `ComfyUiProvider`) built their request bodies by reflection-serializing anonymous
  types, in a package that stamps `IsTrimmable` into its assembly to tell a consumer's trimmer it is safe to
  trim. The claim was false: those calls break under trimming/AOT. They now build `JsonObject`s and serialize
  reflection-free, matching the chat payloads in the same package (`Payloads/OpenAiPayload`). **`verify` now
  fails on ANY warning in a published project** (`node devtools/dev.mjs check-warnings`), because a warning
  nobody fails on is how a shipped claim rots silently — this is what caught it.
- **`GuardedStream.ReadAll` honours `WithCancellation`** — the public async iterator's `CancellationToken`
  parameter lacked `[EnumeratorCancellation]`, so a consumer's `.WithCancellation(ct)` was silently dropped and
  a cancelled caller could receive a fabricated terminal instead of an `OperationCanceledException`. Affects an
  external provider author using the shared read-loop; Lyntai's own providers pass the token explicitly.
- **Governance + telemetry parity for generation (`AddGenerationUsageBudget()`, `AddGenerationRateLimit()`,
  cooldown by default)** — the generation domain now has the LLM front door's governance, REUSING that machinery
  rather than duplicating it: `DeadHostTracker` benches a backend that rate-limits or rejects a key (and counts
  repeated transient faults toward the threshold), `IUsageTracker` accounts spend, and the same token bucket
  throttles. Two boundaries are deliberate and tested. **Cooldown keys are domain-prefixed**, so a host whose
  chat provider and image backend share an id never has a chat outage bench its renders. **Throttling is
  configured separately** (`GenerationOptions.RateLimit`), because a render and a chat turn hit different
  vendors' limits and one shared bucket would let a render starve the chat that requested it. **Spend, by
  contrast, is shared on purpose** — renders record into the same tracker as chat, so "what has this app spent"
  stays one number; only COST caps bind a render (it spends no tokens and claims none). The cap is checked before
  a render *and* before a submission, since submitting is what commits the money for a hosted video whether or
  not anyone fetches it, and `GenerationRenderJobHandler` records what a finished durable render cost — the only
  place that still exists by then. New: `GenerationRequest.Consumer` (round-tripped through the durable-job
  payload, so a resumed render still bills to whoever asked), `GenerationRoutingPolicy.ExemptSoleCandidate` plus
  the `PenalizeAndAdvance`/`CooldownAndAdvance` actions, and a THIRD OTel source/meter `Lyntai.Generation`
  (per-attempt spans, `lyntai.generation.duration`/`.cost`/`.artifacts`) — kept out of the GenAI source because a
  render is not a `gen_ai.*` chat operation, while `gen_ai.system`/`gen_ai.request.model` carry over so spend can
  still be grouped by vendor across both domains. Agent-driven renders default to consumer `"agent"`, so
  `Budget.PerConsumer["agent"]` fences off the runaway-spend case without limiting what a user's own click may
  spend; a model cannot name its own consumer.
- **Generation as agent tools (`AddGenerationTools()`)** — the generation domain exposed as five `ITool`s, which
  is the **entire coupling** between the generation and LLM domains: neither references the other's concrete
  types, and because the LLM side already knows `ITool`, these work in the in-process tool loop *and* — with
  `AddMcpToolHost(...)` — for a CLI agent running its own loop over MCP. `generate_backends` lets a model
  discover what exists and what each backend supports before choosing; `generate` is the inline path; and
  `generate_submit` → `generate_status` → `generate_fetch` is the asynchronous path a video render actually
  needs. **Bytes never enter a tool observation** (a base64 image would blow the context window for nothing): if
  an `IGenerationArtifactSink` is registered the artifacts are delivered to it and the observation says so,
  otherwise it reports type/size/URI. Bad arguments come back as a readable error rather than a throw, so a model
  can correct itself, and unknown arguments pass through as backend options so a model can use a backend's own
  knobs without Lyntai enumerating them.
- **`FalQueueProvider`** (in `Lyntai.Providers.Default`) — the first remote video backend, over **fal.ai's
  queue API**: submit → poll → fetch, pairing with the durable render handler so one integration reaches the
  Wan/Kling/Veo-class models. The **operation id carries its model** (`"model#requestId"`), because the queue's
  status and result URLs need the model while a resumed job hands back only an operation id. A transport failure
  while polling reports **Running, not Failed** — a 500 says nothing about a render that is already paid for and
  probably still going — and an unknown status is likewise not terminal. Artifact reading is shape-tolerant
  (models return `video`/`images`/`audio`), and an unrecognised result is a failure rather than an empty success.
  Cost comes from the response, never inferred from a rate card. **Surface is documented, not measured** (no API
  key to call), so paths are options and the flag says so in the XML docs.
- **`LocalDiffusionProvider`** (in `Lyntai.Providers.Default`) — image generation on a locally-installed
  **stable-diffusion.cpp** (`sd-cli`): no key, no network, no content policy in the path. Inline delivery, since
  a local render blocks until the file exists. The engine and its weights stay the host's to provide (the backend self-maintenance boundary); the
  probe is free and exact (both files present). Two ported details that look incidental and are not: the spawn's
  working directory is the **binary's** directory, because the engine loads `ggml*.dll` from beside itself, and
  sizes are clamped to multiples of 64 within 256–768, which the engine requires and a CPU render makes
  advisable. Unlike the implementation this was ported from, the spawn goes through **`IProcessRunner`** — so it
  gains the BYO-runner seam, kill-the-tree cancellation, and an **inactivity clock with an absolute backstop**
  instead of one wall clock that would kill a healthy slow render. Argv and clamping are production-proven but
  **not measured here** (no engine on the dev machine), so they are pinned by exact-argv tests.
- **Durable renders (`GenerationRenderJobHandler`, `IGenerationArtifactSink`)** — an asynchronous generation
  run as a `Lyntai.Jobs` job, which is where the platform earns its keep over a thin HTTP client: the backend's
  operation id is **checkpointed before the first poll**, so a crash, deploy or restart resumes polling the
  render already in flight instead of submitting — and paying for — a second one. Progress is reported for a UI,
  each poll renews the lease, and a **lost lease stops the handler** (with the operation id in the error) rather
  than letting two workers drive one paid render. A submission no candidate accepts FAILS (a config problem a
  retry can't fix) while a still-working backend retries. Finished artifacts go to an app-implemented
  `IGenerationArtifactSink` — the platform routes and tracks the render; where bytes land stays the app's call
  (the backend self-maintenance boundary/the generation-as-its-own-platform decision). Composes with the existing job machinery (lanes, priorities, backoff, DLQ, cancellation) rather
  than reimplementing any of it, and the payload/checkpoint JSON is hand-written so Core keeps its AOT claim.

### Changed
- **`Lyntai.Tools.Mcp.Hosting` no longer requires ASP.NET Core.** The framework reference on
  `Microsoft.AspNetCore.App` is gone: the MCP protocol lives in `ModelContextProtocol.Core`
  (`StreamableHttpServerTransport` works on plain `Stream`s), and the ASP.NET package only supplied Kestrel
  routing glue. The per-call host now runs on `System.Net.HttpListener` — the right fit for a loopback-only
  ephemeral endpoint, needing no URL ACL or elevation for `127.0.0.1`. A console or desktop app no longer
  acquires the ASP.NET shared framework just to let a CLI agent call its tools. Public API unchanged; the
  existing MCP round-trip tests and the p3 e2e suite pass untouched (and the round-trip now completes in
  under a second).
- **MCP is in the `Lyntai` metapackage**, so a typical install gets both halves without Core acquiring the
  MCP SDK's pinned MEAI abstraction (`docs/DECISIONS.md` — the dependency-footprint package split).

### Added
- **`Lyntai.Generation`** — a NEW package: the generation **platform** (image · video · audio · 3d, and any
  kind you define — `Kind` is an open string, so a non-media artifact uses the same machinery and no `Custom`
  constant is needed). Fallback is a **policy**: `GenerationRoutingPolicy` defaults to the LLM router's §6
  semantics (a content `Refused` surfaces) but a host pairing a hosted backend with a permissive locally-run
  one can set `On(Refused, Advance)` — that is the host's call, not the library's. One capability-aware provider seam
  spanning image, video and audio (and any medium next — `Kind` is an open string, as 3D already ships on real
  aggregators), with three delivery modes because real backends genuinely differ: inline (`IGenerationProvider`),
  async job (`IGenerationJobProvider` — submit → poll → fetch, universal for video and batch music) and streaming
  (`IGenerationStreamProvider` — TTS starts playback before generation ends). Async operations expose their
  **operation id**, so a render survives a restart, composes with `Lyntai.Jobs`, and works with a
  webhook-delivering backend (your app owns the endpoint and calls `FetchAsync`). Backends declare
  `GenerationCapabilities` and the router **pre-filters** on them — unlike chat models, a media backend often simply
  cannot serve a request, and that is a skip rather than a failure. Every backend answers "are you usable?"
  via `ProbeAsync` **without generating anything**, replacing the generate-and-discard test that pattern
  otherwise requires. Chaining is first-class (`artifact.ToInput(role)` → 3d → image → video). Media keeps its
  own `GenerationVerdict` vocabulary but **shares the failure corpus** (`GenerationVerdictClassifier` delegates to
  `LlmVerdictClassifier`), so there is one definition of what a 429 or a content refusal means. Lyntai
  generates nothing itself: no inference, no engine/weights provisioning, no webhook host, no artifact storage
  (`docs/DECISIONS.md` — the backend self-maintenance boundary, the generation-as-its-own-platform decision). The LLM stack gains **zero** dependency on media — the bridge is `ITool`/MCP.
  Async-video/`Jobs` composition, governance parity, the tool bridge and pipelines follow in
  `docs/2026-08-04-generation-platform-plan.md` Plans 4–7.
- **`Lyntai.Generation.Http`** — a NEW package with the first three backends, each an independently registered
  `IGenerationProvider` over a BYO `HttpClient`:
  - **`OpenAiImageProvider`** (inline) — `/images/generations`, switching to `/images/edits` (multipart) when
    the request carries an input image. Both response variants are handled because both occur: inline
    `b64_json`, and a `url`, which is returned **as a URI artifact rather than downloaded** — the platform
    doesn't spend your bandwidth, or guess at auth for someone else's host, uninvited. A URI-only *input* is
    refused for the same reason. A content-policy rejection classifies as **`Refused`**, which is what the
    routing policy acts on.
  - **`Automatic1111Provider`** (inline) — a locally-run Stable Diffusion WebUI: `txt2img`, or `img2img` with
    `init_images` when source bytes are supplied; base64 decodes with or without a `data:` prefix. A WebUI
    that isn't running reports **`NotConfigured`**, not `Failed` — on a fresh machine that's the normal state,
    so routing skips it without penalising it. Its probe asks which **checkpoints are loaded**, because a
    WebUI with none is up but cannot generate.
  - **`ComfyUiProvider`** (**job** delivery) — local and **workflow-driven**: the caller supplies the graph in
    `Options["workflow"]` and optionally `Options["prompt-path"]` (e.g. `"6.inputs.text"`) to say where the
    prompt belongs, so `Prompt` may be null and no default graph is ever invented. Submit → poll history →
    fetch, with outputs returned as **view URIs** (a local video is easily 100 MB). An empty history reads as
    *running*, not failed. **Its surface is documented rather than measured** — no instance was available —
    so every endpoint path is a settable option and the parsing degrades to "not finished" rather than
    inventing an artifact.

  Shapes for the first two are ported from a sibling app's production implementation. 42 tests, all through a
  stubbed handler — nothing leaves the machine and no generation is billed.

## 1.2.2 — turn-free backend auth + pinned self-install (2026-08-03)

Completes the "ask and drive the backend about itself, without spending a turn" family that 1.2.0 started
(`ProbeAsync` / `UpdateAsync`): a host can now also find out **whether the backend is signed in, and as
whom**, drive sign-in/sign-out, and **pin a named version** of the backend. All generic Core capabilities —
the claude CLI is the first implementer, not the shape.

### Added
- **`IProviderAuth` + `ProviderAuthStatus` / `ProviderLoginRequest` / `ProviderAuthResult`** (Core,
  `Lyntai.Llm`) — an OPTIONAL provider capability answering the one thing every consumer needs settled
  before a turn can possibly succeed: `StatusAsync` reports `{ Authenticated, Method?, Account?, Detail? }`
  **without running a completion**. Previously a consumer either ran a completion and pattern-matched the
  failure string (a wasted, possibly billed turn) or shelled out to the backend's CLI itself — the bespoke
  provider handling Lyntai exists to remove. **"Not signed in" is a VALUE, not an exception.** `LoginAsync`
  / `LogoutAsync` drive the backend's own flows. Discovered by pattern-matching
  (`provider is IProviderAuth a`) like the other capabilities, so a backend with no login story (an
  API-key provider, a local GGUF runtime) simply doesn't implement it. `Method` and
  `ProviderLoginRequest.Mode` are free-form strings on purpose: another backend's account kinds must fit
  without an enum change. **Lyntai never stores credentials** — the backend owns its own.
- **`IProviderVersionInstaller` + `ProviderInstallRequest`** (Core, `Lyntai.Llm`) — drive the backend's own
  installer for a **named** version (`{ Version?, Force }` → the existing `ProviderUpdateResult`, so
  callers keep one result type for all self-maintenance). This is the difference between *pinning* a
  known-good version and merely taking whatever `UpdateAsync` gives you; `Updated` therefore also covers a
  deliberate **downgrade**. Lyntai still never downloads or stores a binary itself — see
  `docs/DECISIONS.md` — the backend self-maintenance boundary for where that line now sits.
- **`ClaudeCliProvider` implements both** — `claude auth status --json` / `auth login [--claudeai|--console]
  [--email <e>] [--sso]` / `auth logout`, and `claude install [stable|latest|<version>] [--force]`, through
  the same BYO `IProcessRunner` + command seams (and therefore the same Windows npm-shim handling) as a
  completion, from the neutral working directory, with no stdin. Notes on the contract a UI can rely on:
  `--json` is passed **explicitly** even though it is the CLI's default, so a build that predates `auth`
  rejects an unknown *flag* instead of treating the words as a **prompt** and spending a turn; the parsed
  state **wins over the exit code** (a signed-out CLI may report its state and still exit non-zero — that
  is an answer, not a broken backend); `LoginAsync` **blocks** until the browser flow finishes, fails, or a
  bounded 10-minute budget expires (never a hang), and `ct` abandons the wait; an unrecognized login `Mode`
  or a flag-shaped `Email`/`Version` is **refused without spawning anything**, so a free-form value can
  never become an invented backend flag.

- **`Lyntai.Providers.CodexCli`** — a NEW package: the authenticated OpenAI `codex` CLI as a provider
  (`AddCodexCliProvider()`, id `codex-cli`), so a fallback chain can span two independent CLI agents. It is
  the second implementer of the shared CLI seam below, which is what proves that seam generic rather than
  claude-shaped. Every command, flag and event shape was **measured against codex-cli 0.146.0** — `--help` for
  the argv, plus one real successful turn (through the `--oss` local-model path, so no tokens were spent) and
  one real failed turn for the JSONL. Three measured details that a guess would have gotten wrong:
  `--skip-git-repo-check` is **required** (codex refuses to run outside a git repo, and the engine spawns from
  a neutral temp dir); `codex login status` prints **prose** and rejects `--json`, so its auth parse is a
  conservative prose sniffer that returns "unknown" rather than guessing a signed-in state; and a bare `error`
  line — plus an `item.completed` whose item type is `error` — are **not** terminal (both appeared in the run
  that went on to succeed), so only `turn.failed` fails a call. It deliberately does **not** implement
  `IProviderVersionInstaller`: `codex update` takes no target, so this backend genuinely cannot pin a version.
  Completions run `--sandbox read-only` by default (a text completion shouldn't edit your disk); raise it with
  `new CodexCliDialect { SandboxMode = "workspace-write" }`.
- **Portable (non-global) CLI installs are a first-class wiring** — `AddClaudeCliProvider(command, environment)`,
  `AddClaudeCliAgentSession(command)` and `AddCodexCliProvider(command, environment, dialect)` now take the
  path to a CLI your app ships or unpacks itself, plus extra environment variables for that install (its own
  `CODEX_HOME` / `CLAUDE_CONFIG_DIR`), so a bundled backend needs no process-wide environment variable. The
  environment applies to the maintenance spawns too, so a probe/auth check reports the PORTABLE install's
  state rather than the machine-wide one's. `IsAvailable` now **verifies an explicit command exists** (via the
  new `ProcessRunner.CommandExists`, including an extensionless launcher rescued by its `.cmd` sibling)
  instead of trusting it — a missing portable copy makes the router skip that candidate rather than surface as
  a failed turn.
- **`CliProviderEngine` + `ICliProviderDialect` / `CliProviderDialectBase` / `CliOutputEvent` /
  `CliPromptDelivery` / `CliCommand`** (Core, `Lyntai.Llm.Cli`) — the generic engine behind ANY spawned-CLI
  backend, so adding one is a **dialect class plus a forwarding provider**, not a second copy of the rules.
  The engine owns everything that isn't backend-specific: command resolution (explicit override → the
  dialect's env vars → its default exe), spawn hygiene (no shell, neutral cwd, Windows launcher shims),
  timeouts as an inactivity clock with an absolute backstop, `LlmVerdictClassifier` verdicts, empty output as
  `Failed`, streaming order (content chunks then exactly one `Final`/`Error`), and probe → run → re-probe
  self-maintenance. A dialect supplies the vocabulary: argv, prompt delivery (stdin **or** a trailing
  argument), line parsing, and only those maintenance commands the backend verifiably has —
  `CliProviderDialectBase` claims **no** optional capability by default, so a backend is never credited with
  one that wasn't measured. `ClaudeCliProvider` is now this composition (`ClaudeCliDialect` + the engine);
  its members are unchanged and its ~90 existing tests pass untouched. A dialect can also report an **in-band
  turn failure** (`CliOutputEvent.Failure`) — needed because a CLI can print `turn.failed` and still exit 0,
  which would otherwise be flattened to a bare `Failed` with no reason; the message is classified, so a 401
  becomes `AuthFailed` (cools the host) rather than a generic retry.

### Fixed
- **The leak scan no longer fails closed on a pending deletion** (`devtools/scripts/check-sensitive.mjs
  --tree`) — a tracked file already removed from the working tree but whose deletion isn't staged yet (an
  ordinary mid-refactor state) read as "unscannable" and blocked `verify` with what looked like a leak report.
  A file that is *gone* has no content to leak, so it is now skipped and **reported** (never silently — a scan
  that skipped something must not print a bare "clean"). Fail-closed still applies to a file that exists but
  cannot be READ, which is the case that could actually hide something; both directions are covered by a
  reproduction of the original failure and an unreadable-path check.

### Note on binary compatibility
The optional parameters added to `ClaudeCliProvider`'s constructor and to the `AddClaudeCli*` extensions are
**source**-compatible but not **binary**-compatible: recompile against this version rather than dropping the
assembly in. Allowed in a minor by `docs/DECISIONS.md` — the deferred-SemVer-strictness rule (all consumers are first-party and build from
source); no member or type was removed.

### Changed
- **`node devtools/dev.mjs doctor` also checks version AUTHORSHIP** — `VersionPrefix` must equal the newest
  `v*` release tag, which is true by construction between releases (the release workflow bumps it *as part
  of* releasing). A new `check-version-bump` pre-commit guard blocks a staged hand-edit of `<VersionPrefix>`
  or a hand-stamp/removal of the CHANGELOG's `## Unreleased` heading, with `LYNTAI_RELEASE=1` as the
  pipeline's (and a deliberate repair's) escape hatch. This closes a real failure mode measured in a
  sibling repo: the release workflow bumps *from* whatever `VersionPrefix` says, so a helpful-looking manual
  bump silently moves the baseline and the next release publishes the version **after** the intended one
  (a hand-edited `0.1.2 → 0.2.0` published `0.3.0`; `0.2.0` went from unreleased to skipped). The existing
  consistency checks all stayed green through it — consistency was never the property at risk, authorship
  was. See `docs/DECISIONS.md` — the release-pipeline version-authorship rule.

## 1.2.1 — 2026-07-29

### Fixed
- **A Windows npm/nvm CLI shim now spawns** (`ProcessRunner`, Core) — an npm/nvm global install drops
  three launchers side by side: an EXTENSIONLESS POSIX script (`claude`), a `claude.cmd` and a
  `claude.ps1`. CreateProcess can't exec the extensionless one, so whenever the command resolved to it —
  a `where.exe` hit list without the `.cmd`, or a caller-supplied/`CLAUDE_CMD` path pointing straight at
  the shim — every spawn failed with *"The specified executable is not a valid application for this OS
  platform"* on an install that otherwise works. The runner now swaps a non-exec'able launcher for its
  spawnable **sibling** (`.cmd`/`.bat`/`.exe`/`.com`, then `.ps1` via the existing PowerShell host).
  Only paths with a directory component are probed, so a bare command name can never pick up a same-named
  file from the current directory. This is in the shared spawn path, so it fixes every caller at once —
  the reported symptom was `ClaudeCliProvider.ProbeAsync`/`UpdateAsync` reporting `Available: false` /
  `Succeeded: false` for a working shimmed CLI (`TASKS.md` CLI2, found consuming 1.2.0 on Windows).

## 1.2.0 — turn-free backend probe + self-update seam (2026-07-29)

A host can now show what its LLM backend actually IS — version, and where the backend can say so, model —
without spending a turn to find out, and can drive that backend's own updater. Generic: the claude CLI is
the first implementer of a Core capability, not the shape of it.

### Added
- **`IProviderInstallation` + `ProviderProbeResult`** (Core, `Lyntai.Llm`) — an OPTIONAL provider
  capability: `ProbeAsync` asks the backend what it is **without running a completion** (no tokens, no model
  call) and reports `{ Available, Version, Model?, Detail }`. Stronger than `ILlmProvider.IsAvailable`,
  which is a cheap guess that never contacts anything. Fails safe — an absent/stalled/erroring backend is
  `Available: false` with the reason in `Detail`, never a throw. A separate interface rather than members on
  `ILlmProvider`, so a provider that can't answer cheaply simply doesn't implement it and callers
  pattern-match (`provider is IProviderInstallation p`) over the registered provider collection.
- **`IProviderUpdater` + `ProviderUpdateResult`** (Core, `Lyntai.Llm`) — the sibling capability for a backend
  that ships its own updater: `UpdateAsync` runs it and reports `{ Succeeded, Updated, FromVersion,
  ToVersion, Detail }`. Backends have no check-only mode, so "was an update available?" is answered after the
  fact by `Updated` (the version moved). Lyntai drives the updater the backend already ships; it never
  provisions, downloads or pins a binary (that stays the host's concern).
- **`ClaudeCliProvider` implements both** — `claude --version` for the probe, `claude update` for the
  updater, through the same BYO `IProcessRunner` / `LYNTAI_PROVIDER_CMD` / `CLAUDE_CMD` seams as a
  completion, from the neutral working directory, with no stdin. `--version` is the ONLY turn-free question
  asked, deliberately: the CLI treats an unrecognized token as a **prompt** and spends a turn answering it,
  so probing by guessing subcommands would silently cost tokens. A probe stalls out after 30s (a version
  readout is sub-second work); an update gets the configured provider clocks, since it legitimately
  downloads.
- `ProviderProbeResult.Model` is **null against today's claude CLI** — it has no turn-free way to report its
  resolved model, and the probe never guesses one. Read the model actually used from
  `AgentStreamEvent.UsageFinal.Model` after a turn; the field fills in only if a build labels one on its
  version line (`model: x`), or for a backend that knows its loaded weights.
- The provider stub answers `--version` and `update|upgrade` before reading stdin, so both paths are
  covered by a real spawn in tests.

## 1.1.0 — generic CLI tool-hosting (2026-07-29)

CLI tool-hosting is no longer claude-shaped: the host is generic and each CLI contributes only its flags
and config-file shapes. Rationale in the 1.0 API sign-off pass (git history); the minor-with-a-break versioning call
is the deferred-SemVer-strictness rule.

### Breaking
- **`Lyntai.Providers.ClaudeCli.Mcp` is removed** (package and its `AddClaudeCliMcpTools()` extension).
  It had shrunk to one line of sugar, which does not justify a package id. **Migration — replace the
  package reference with `Lyntai.Tools.Mcp.Hosting` and the call with the dialect:**
  ```diff
  - .AddClaudeCliMcpTools()
  + .AddMcpToolHost(new ClaudeCliMcpDialect())     // Lyntai.Tools.Mcp.Hosting + Lyntai.Providers.ClaudeCli
  ```
  Host tweaks that would have gone to `AddClaudeCliMcpTools(configure)` go to the second parameter of
  `AddMcpToolHost(dialect, configure)`. Behavior is unchanged. Shipping in a minor per the deferred-SemVer-strictness rule (every consumer
  is currently first-party).

### Added
- **`Lyntai.Tools.Mcp.Hosting`** — the provider-neutral half of CLI tool-hosting, split out of the removed
  package (which was named for one consumer but referenced only `Lyntai.Core`). It owns the ephemeral
  loopback MCP server, the `ITool` bridge, token minting, temp-file handling and teardown;
  `AddMcpToolHost(dialect, configure?)` wires it. The OUTBOUND twin of `Lyntai.Tools.Mcp`.
- **`IMcpCliDialect` / `McpEndpoint` / `McpCliContext`** (Core, `Lyntai.Agents`) — the per-CLI half:
  flag names and config-file shapes, and nothing else. Supporting another CLI that runs its own agent
  loop is now one small class, no new package and no change to the host. In Core (not the host package)
  so a provider can ship a dialect without taking on the ASP.NET Core dependency — which would also cost
  the provider its AOT compatibility.
- **`ClaudeCliMcpDialect`** (`Lyntai.Providers.ClaudeCli`) — the `claude` flags/config shapes, now living
  with the claude provider. Costs that package no new dependencies.
- **`McpToolHostOptions`** — the MCP server name and bind address are configurable instead of hard-coded.

### Changed
- **`ICliToolProvisioner` is resolved KEYED by provider id**, first registration also taking the unkeyed
  slot as a fallback. Previously an unkeyed `TryAddSingleton`, so two CLI providers that each run their
  own agent loop collided — first registration won and the wrong dialect was injected into both.
- **`Lyntai.Providers.ClaudeCli` stays AOT-compatible and ASP.NET-free.** Only the dialect moved into it;
  the Kestrel host did not. Apps using the plain CLI provider gain no new runtime requirement.

### Internal (no public surface change)
- **OpenAI-compatible endpoint/auth rules deduped** into `OpenAiEndpoint`. `OpenAiCompatibleProvider` and
  `HttpEmbedder` each carried their own copy of the flavor resolution, the Azure `/openai/v1` rule, the
  `/v1`-suffix logic and the `api-key` header block — differing only in route name. A drift between the two
  copies would have been silent (chat keeps working while embeddings 404, or the reverse).
- **`LyntaiBuilder` qualification cleanup** — ~55 fully-qualified `Lyntai.Llm.Caching.…`-style references
  replaced with usings.

## 1.0.0 — API freeze (2026-07-28)

**Lyntai 1.0.** The adoption gate is met (three sibling apps on 0.31.1) and, before the permanent surface
freeze, a multi-agent adversarial API review + a read-only consumer-usage review settled the public
surface (the 1.0 pre-freeze API review — git history). **From 1.0, SemVer 2.0 is in force** — no breaking public-API change
without a major bump, gated by `ApiSurfaceTests` (the 1.0 API freeze). This release also collapses the accreted 0.x
migration ledger into clean per-domain baselines (the pre-release migration-folding rule one-time exception).

### Breaking
- **Migration baseline reset (consumer action required).** The 0.x SQLite (16) and Postgres (14)
  migrations are collapsed into **9 per-`StorageFeature` baselines** each (`202607280001..0009`). The NET
  schema is UNCHANGED — a schema-equivalence gate (`MigrationSchemaSnapshotTests` byte-level for SQLite,
  `PgMigrationSchemaSnapshotTests` catalog-level for Postgres) proves it — but the ledger is renumbered.
  **Before the first 1.0 run, drop your `lyntai_*` tables (including `lyntai_version_info`) or delete the
  dev database**; Lyntai recreates them. One-time, pre-1.0 only — post-1.0 the ledger is append-only.
- **Public-surface shrink/settle** (pre-freeze): `Lyntai.Tools.Mcp.McpTool`,
  `Lyntai.Providers.OpenAiCompatible.ProviderDetect` (incl. `Detect`), and
  `Lyntai.Providers.ExtensionsAi.LyntaiChatClient` → `internal`; FluentMigrator migration classes removed
  from the public surface; `LocalModelOptions.AntiPrompts` → `StopSequences`;
  `OpenAiCompatibleOptions.Flavor`/`OpenAiCompatibleEmbedderOptions.Flavor` `string` → `OpenAiFlavor` enum;
  `IVectorStore` gains a required `DeleteAsync(collection, id)`.

### Added
- **`IScorer.Applies(ScoreContext)`** — an optional default-interface predicate to gate a scorer
  declaratively, checked by `IScoringService` before `ScoreAsync` (distinct from `ScoreAsync` returning
  null = "ran, no score"). Non-breaking to existing scorers.
- **`IVectorStore.DeleteAsync(collection, id)`** — single-vector removal across InMemory / SQLite /
  Postgres (pgvector), for incremental collection updates without a full rebuild.
- **`OpenAiFlavor` enum** (`Auto`/`OpenAi`/`Ollama`/`OpenRouter`/`AzureOpenAi`) — a typo-safe replacement
  for the old magic-string flavor; `Auto` = URL-detected.
- Member-level XML docs on non-obvious frozen surface: `PostgresVectorStore` search/upsert/remove,
  `HttpEmbedder.EmbedAsync` (throw contract), `DpapiSecretProtector` (all-input → `CryptographicException`),
  `ClaudeCliProvider.IsAvailable` (optimistic BYO-runner).
- **Built-in `IEmbedder` for OpenAI-compatible endpoints** (EMB1): `Lyntai.Providers.OpenAiCompatible` now
  ships `HttpEmbedder` + a `builder.AddOpenAiCompatibleEmbedder(id, o => { o.BaseUrl; o.Model; o.ApiKey; })`
  method, so an app already talking to an OpenAI-compatible chat endpoint can turn on semantic memory
  (`ISemanticMemory`) **without a BYO embedder**. It POSTs the batched `{model, input[]}` body and extracts
  vectors tolerantly from either the OpenAI/LM-Studio `data[].embedding` shape (re-ordered by the
  authoritative `index`) or Ollama's `embeddings[[…]]` shape — one impl covers OpenAI, LM Studio, OpenRouter,
  Azure, and local Ollama. Endpoint + flavor reuse the chat provider's `ProviderDetect` (Ollama → native
  `/api/embed`; a bare Azure resource → `/openai/v1/embeddings`; else `/v1/embeddings`, not double-prefixing a
  `/v1` base) and the same BYO-`HttpClient` seam; the per-call deadline is `LyntaiOptions.ProviderTimeout`.
  `OpenAiCompatibleEmbedderOptions.BatchSize` splits an over-cap input list into several requests. Pairs with
  the existing in-memory / `UseSqliteVectorStore` / pgvector vector stores. Additive — no breaking change.
  Live-gated Ollama coverage sits alongside the chat provider's (`LYNTAI_LIVE_OLLAMA`, embed model via
  `LYNTAI_OLLAMA_EMBED_MODEL`, default `nomic-embed-text`).

## 0.31.0 — 1.0-prep API sign-off + the curated metadata catalog (2026-07-27)

**1.0-prep: infrastructure + the final API sign-off pass**, plus the curated catalog's evolution into a
searchable, metadata-carrying store. The whole public surface was audited name-by-name against the design
contract and the .NET ecosystem's naming conventions; the resulting breaks are pre-1.0 (1.0 itself is
adoption-gated — see ROADMAP). Decisions recorded in the 1.0 API sign-off pass (git history). **One released DB change:**
the CMEM6 migration `202607270003` folds the released `Source` and the same-batch `Title` into the new
`Metadata` field and drops both columns (data-preserving backfill); every other renamed C# member maps onto
a frozen column via SELECT aliases.

### Added
> A push/PR CI workflow was briefly added here and then removed by decision: verification stays MANUAL
> (`node devtools/dev.mjs verify` before any commit/release) and releases stay manual (`release.yml`,
> triggered by hand) — see `docs/DECISIONS.md` — the manual-verification call.
- **`ICuratedMemoryStore` metadata field + query index** (CMEM6): `CuratedMemory` gains an arbitrary
  app-owned `string→string` `Metadata` map (`title`, `source`, `author`, `category`, …) — stored as one
  opaque JSON field per backend (via `CuratedMetadataJson`) and made QUERYABLE by a `metadataMatch` argument
  on `ListAsync`/`SearchAsync` (matches every given key/value pair exactly — AND). A plain relational
  `lyntai_curated_meta(memory_id, key, value)` index backs the query, so metadata filtering is identical
  across SQLite/Postgres/InMemory with no `jsonb`/JSON-function divergence; migration `202607270003` adds the
  column + index. **Breaking (pre-1.0):** `CuratedMemory` drops `Source` and `Title`, and `AddAsync`/
  `UpdateAsync` drop those params — both fold into `Metadata`. The migration backfills the existing
  `source`/`title` values into it before dropping the columns (data-preserving); a titled prompt lead is now
  rendered app-side from a `title` metadata key, and `SearchAsync` narrows to content-only. See
  `local/superpowers/specs/2026-07-27-curated-metadata-design.md`.
- **`ICuratedMemoryStore.UpdateAsync(..., kind:)`** (CMEM5): re-categorise a curated entry in place — an
  optional `kind` (COALESCE; null = leave unchanged) moves a note between kinds keeping its id and
  `created_at` instead of forcing a remove+re-add. All three backends.
- **`ICuratedMemoryStore.SearchAsync`** (CMEM4): keyword search over the curated catalog — matches CONTENT,
  with the `ListAsync`-family strict filters (`kind`/`taskKey`/`scope`, `enabledOnly` default false, the
  `metadataMatch` map) and a `limit` cap; a whitespace query returns empty (`ListAsync` is the enumeration
  path). Reuses the lexical-memory index machinery per backend, with the same documented divergence and
  fail-open behavior as `IMemoryStore.RecallAsync`: SQLite matches any ≥3-char token via a `lyntai_curated_fts`
  FTS5-trigram table (bm25-ranked, LIKE fallback); Postgres matches a contiguous substring via
  pg_trgm-accelerated ILIKE (recency-ranked, GIN-indexed); InMemory substring/recency. The SQL curated stores
  gained the optional `ILogger` constructor parameter the memory stores already had.
- **SourceLink / deterministic release builds** (`src/Directory.Build.props`): `PublishRepositoryUrl` +
  `ContinuousIntegrationBuild` under GitHub Actions (the manual `release.yml` pipeline) — stepping into
  Lyntai from a consuming app resolves sources from the repo.
- **Azure OpenAI as a first-class flavor**: `AddAzureOpenAiProvider(...)` preset,
  `ProviderDetect.AzureOpenAi` (detects `*.openai.azure.com`), bare-resource endpoint completion to
  `/openai/v1/chat/completions`, and the `api-key` header sent alongside `Authorization: Bearer`.
- **`IKeyValueStore.ListKeysAsync(prefix?)`** — enumerate stored keys (ordinal order, case-sensitive
  starts-with) on all three backends; `LikePattern.StartsWith` helper for SQL prefix patterns.
- **`IResponseCache.RemoveAsync(key)`** — evict one poisoned/stale entry without waiting out its TTL,
  on all three backends.
- **`IJobQueue.GetAsync(id)` / `ListAsync(status?, lane?, limit)`** — the front door's read side; apps
  watch jobs without injecting the storage-layer `IJobStore`.
- **`AddPlaintextSecretVault()`** — the LOUD dev-only opt-in for an unencrypted vault (see the
  `AddSecretVault` break below).
- **`LyntaiBuilder.AddScorer(Func<IServiceProvider, IScorer>)`** and **`AddEmbeddings<TEmbedder>()`** —
  factory/generic registration parity with the other seams.
- **`IProcessRunner.StreamLinesAsync` `maxDuration`** — an optional wall-clock backstop alongside the
  inactivity window (a slowly-dripping stream can no longer run unbounded).
- **`Lyntai.Llm.Streaming.GuardedStream` + `InactivityClock`**: the provider streaming read-loop
  (arm-the-inactivity-clock → read → stop-the-clock, caller-cancel rethrow, per-provider fault→terminal
  mapping) now lives once in Core — the hand-rolled copies in all five streaming providers were exactly
  where the wall-clock timeout bug shipped twice. BYO `ILlmProvider` authors should iterate it instead
  of hand-rolling the loop.

### Fixed
- **Rate limiter honors live option retunes** (it documented them but froze rates at construction):
  bucket rate/burst now resolve from current options on every acquire, so a global limit enabled after
  startup (env override / admin) throttles, and a per-consumer rate change applies to the existing
  bucket immediately. An explicit zero-rate consumer now refuses after its burst instead of throwing.
  The verdict classifier's custom-matcher list is also read as a lock-free snapshot per classification.
- **Streamed runs no longer buffer unbounded stderr**: `ProcessRunner.StreamLinesAsync` drains stderr
  as a rolling 500-char tail (all it ever reported) instead of `ReadToEndAsync` — a child spewing MBs
  of diagnostics while streaming can't grow the parent's memory. `RunAsync` still returns full stderr
  (that's its contract).

### Breaking (pre-1.0, unreleased batch)
- **`LyntaiBuilder.DefaultCandidates` → `UseDefaultCandidates`** — hard rename, no shim: the method SETS
  (replaces) the fallback chain, and "Use" is the set-semantics builder family.
- **`UseSqliteStorage` / `UsePostgresStorage` bool pair → `SchemaMigration` enum**
  (`OnStartup` / `OnFirstUse` / `None`) — `UseSqliteStorage(path, migrate: false, deferMigration: true)`
  ambiguity is gone; the enum names the lifecycle.
- **`AddSecretVault` now REQUIRES the encryption key** (throws `ArgumentException` on null/empty): a
  "secret vault" must never silently store plaintext. Dev/testing opt in loudly via
  `AddPlaintextSecretVault()`.
- **`IResponseCache.TryGetAsync` → `GetAsync`** (null-on-miss, matching `IKeyValueStore`/`ISecretVault`
  naming); interface also gained `RemoveAsync` (BYO impls must add it).
- **`IUsageTracker` is fully async**: `Record/Total/Reset` → `RecordAsync/TotalAsync/ResetAsync`
  (`ValueTask`); per-consumer totals aggregate case-insensitively across all three backends.
- **`IProcessRunner`**: `timeout` parameters renamed `inactivityTimeout` on both methods (they always
  were inactivity clocks — the name now says so); `StreamLinesAsync` gained the `maxDuration` parameter
  before `workingDirectory`. `ProcessResult` replaces `TimedOut : bool` (ctor position) with
  `TimeoutKind : ProcessTimeoutKind` (`None`/`Inactivity`/`MaxDuration`); `TimedOut` remains as a
  computed property and `Success` still excludes timeouts.
- **Renames for what things ARE:** `CuratedMemory.Task` → `TaskKey` (a scoping key, not a
  `System.Threading.Tasks.Task` — DB column unchanged, aliased in SELECTs);
  `OpenAiCompatibleOptions.NumCtx` → `ContextSize` (`int?`; `LocalModelOptions.ContextSize`
  `uint?` → `int?` to match); `UsageLive`/`UsageFinal` members gained the `*Tokens` suffix
  (`InputTokens`, `OutputTokens`, `CacheReadTokens`, + `CacheCreateTokens` on final).
- **Wire-format internals are now `internal`:** `ClaudeArgs`, `ClaudeAgentArgs`, `StreamJsonParser`,
  `StreamJsonEvent(+Kind)` (ClaudeCli); `OpenAiPayload`, `OllamaPayload` (OpenAiCompatible). They were
  implementation detail of the providers, never a consumer seam.
- **SQLite `ListKeysAsync`** (new API, noted for completeness): prefix matching is case-SENSITIVE
  (BINARY `substr`, not `LIKE` — SQLite's `LIKE` is ASCII case-insensitive and would have broken the
  cross-backend contract).
- `IScorer.ScoreAsync`'s `CancellationToken` gained `= default` (source-compatible; binary-identical).

`ApiSurface` baselines regenerated deliberately for all 11 assemblies — the baseline renderer itself now
also emits `sealed`/`abstract`/`static`/`required` modifiers, so a future accidental modifier change
fails the surface test too.

## 0.30.0 — 2026-07-26

Two bodies of work: (1) consumer-driven generic ergonomics from an agent-manager desktop adopter
(CLI1/TL1/TL2/PR1) plus the source-study curated-memory papercuts (CM1/CM2) — all additive; and (2) a
**whole-library foundation-hardening pass** (six parallel reviews → ~80 findings → correctness fixes,
structural dedup, and test-suite hygiene across every package, then a second adversarial review of the
pass's own diff). No new migration. **Breaking changes below (pre-1.0 minor-bump policy)** — see the
"Breaking" paragraph in the hardening section.

### Changed / Fixed — foundation-hardening pass
**Correctness (behavior fixes):**
- **Router:** thrown provider errors now classify through `LlmVerdictClassifier` (a thrown 429 cools the
  host instead of hammering it); an EMPTY provider stream (zero chunks, or Final with no content) is a
  failure that falls over / ends with a terminal Error chunk — never a silent end.
- **Rate limiter:** per-consumer buckets are case-insensitive like their options map ("Chat"/"chat" no
  longer each get a full rate); a cancelled wait refunds its permit and PROPAGATES the cancellation
  (was: a fabricated `RateLimited` reply + a polluted refusal metric). **Behavior note** for BYO
  `IRateLimiter` impls: cancellation should now throw, not return false.
- **Env config:** every numeric `LYNTAI_*` knob parses invariant — on a comma-decimal locale (de-DE)
  `"1.5"` used to parse as **15** (a silently 10x-wrong timeout).
- **ProcessRunner:** the stdin observe after stdout EOF is bounded by the inactivity clock (a child that
  closed stdout but never drained stdin could hang the call forever without a `maxDuration`).
- **Guards:** chained arg-rewriting guards now COMPOSE on the tool-call gate (`GuardRail` overrides
  `InspectToolCallAsync` with an args-aware re-thread; the interface default couldn't compose).
- **Chat orchestration:** the input gate runs on the RAW user message BEFORE memory composition — an
  input-gate Replace used to persist the whole redacted composed prompt, re-storing recalled facts as a
  new record every turn (compounding memory growth).
- **Prompts:** placeholder substitution is single-pass — a var value containing `{otherKey}` stays
  literal (was order-dependent injection over dictionary order).
- **Bridges:** prose alongside native tool calls survives transcript replay (OpenAI payload + MEAI
  forward bridge); the reverse bridge maps declaration-only tool schemas (`AIFunctionDeclaration`);
  streamed OpenAI-flavor requests send `stream_options.include_usage` so streams stop bypassing
  budget/telemetry accounting; the ephemeral MCP config (bearer token) is owner-only on Unix.
- **Jobs/scheduler:** a corrupt persisted next-run self-heals (re-anchor + overwrite) instead of
  silently freezing the schedule forever; the impossible-cron error names the expression.
- **DI:** `AddLyntai` now also throws when an `ILlmClient` is pre-registered and an `IRefusalMatcher`
  was added (it would have been silently ignored); conversation-enrichment wrapping preserves a BYO
  store's lifetime; `AddEnvelopeSecretVault` + a BYO `ISecretVault` no longer throws `InvalidCastException`.
- **Storage:** all async store methods open connections via `OpenAsync` (Postgres no longer blocks a
  threadpool thread per call); FTS recall has a deterministic id tiebreak; `InMemoryConversationStore`
  throws on a duplicate thread id like the SQL backends; Postgres `AppendMessageAsync` retries a
  transient seq race instead of surfacing a raw unique-violation.

**Structural dedup (drift-prevention):**
- **`JobStoreSql` + `JobRow` (Core):** the relational job stores' state machine (fence predicate, every
  transition, insert, reads) and row materialization live once — executed by both backends with booleans
  bound as parameters; only the claim statement stays per-dialect.
- **`DelegatingLlmClient` (Core, public):** the decorator base all five front-door decorators now derive
  from — BYO decorators can too.
- **`LazyMigratingConnectionFactory` (Core, public):** the once-only/retry-on-transient-failure lazy
  migration gate (now also covering `OpenAsync`), wrapped by both packages' migrating factories.
- **`VectorMath.Cosine` (Core, public)**, **`StorageFeatures.TagPasses`**, `StreamJsonFields.ReadUsage`,
  `GuardRail` shared gate loop + `Redact`, router `LiveCandidates` preamble, shared `JsonArgs` in the
  MCP toolset, one `LyntaiOptions` env-parse helper set, one non-convergence tail in `ToolLoop`.

**Breaking (pre-1.0):** `ChatResult.BlockReason` → `Detail` (the old name lied for non-blocked failures);
`GuardOutcome.IsAllow` removed (unused); `CandidateDedup` is now internal; `IRateLimiter` cancellation
semantics (above). `ApiSurface` baselines updated deliberately for all of the above.

**Tests:** +~30 targeted regression tests (TDD per fix); shared `Fakes/` helpers (`TestPaths`,
`TempDbPath`, one `FakeProcessRunner`, `MutableClock` relocated); the six process-global
`ClearAllPools()` re-introductions replaced with per-db pool clears; duplicated contract tests removed;
`RecallAsync(limit:)`/scoped `ForgetAsync` and the `SkipAllPermissions`+ReadOnly matrix now pinned.

**Round 2 (adversarial review of the pass itself)** — a workflow-backed review of this branch's own diff
confirmed and fixed five regressions the pass had introduced: the chat orchestrator now gates the
COMPOSED prompt too (recalled memory can't bypass input guards; the memory-compounding fix stands);
prompt placeholder keys are unrestricted again (hyphen/dot/CJK keys substitute — the single-pass rewrite
had narrowed them to ASCII identifiers); the stdin inactivity clock counts a child's active DRAINING as
liveness (pipe-granular slice writes re-arm it) and an observe/remove kill classifies as Timeout; a THROWN
transport error can no longer surface as a terminal Refused on a keyword match; and streamed OpenAI usage
is actually read (the SSE loop runs to `[DONE]` and parses the trailing empty-choices usage chunk).
Plus: consumer identity is now case-insensitive END-TO-END (usage-tracker totals aggregate across casings
— closes a 2× per-consumer budget overspend; **behavior note** for the SQL trackers' `Total(consumer)`/
`Reset(consumer)`), the dialect-neutral job-claim predicate is shared (`JobStoreSql.ClaimCandidateWhere`),
the one remaining sync connection open is async, and the `.ps1`-hosting exception to the spawn-hygiene
rule is documented where the rule lives.

### Added
- **Headless "skip all permissions" for the Claude agent session (CLI1)** — `ClaudeAgentOptions` gains an
  opt-in `SkipAllPermissions` bool. When set, `ClaudeAgentArgs.Build` emits `--dangerously-skip-permissions`
  and SUPPRESSES the conflicting `--permission-mode` / `--allowedTools` (the CLI rejects combining them), so a
  headless `-p` run against the user's OWN machine/resources no longer hangs waiting for a permission
  responder. The always-denied flow tools (AskUserQuestion/ExitPlanMode/EnterPlanMode) and the caller's
  `DisallowedTools` (+ the ReadOnly write-tool denial) are still honored. Documented as opt-in/dangerous.
- **Per-run token usage on `ToolLoopResult` (TL1)** — `ToolLoopResult.Usage` (nullable `LlmUsage`) aggregates
  every front-door call the loop made (summed input/output/cache-read tokens; cost summed when any call
  reported one, else null; null overall when no provider surfaced usage). A tool-loop consumer gets a per-run
  token/cost figure without wrapping `ILlmClient` in its own front-door decorator.
- **Live progress from `IToolLoop` (TL2)** — `IToolLoop.StreamAsync(req, maxIterations?, ct)` yields
  `AgentStreamEvent`s as the loop runs: a `ToolCall` then `ToolResult` per tool round-trip (so an interactive
  UI shows tool chips live), assistant `TextDelta`(s), a `UsageFinal` when usage was reported, and one terminal
  `SessionEnded`. Mirrors `IAgentSession.StreamAsync` (no `SessionStarted` — a Lyntai-driven loop has no
  external session id); events are TURN-granular (the native path needs the whole reply to read its structured
  tool calls). `RunAsync` now folds the same shared core, so both doors stay in lockstep. `StreamAsync` is a
  DEFAULT interface method (a BYO `IToolLoop` that only implements `RunAsync` gets a functional post-hoc stream
  for free; the built-in `ToolLoop` overrides it with a live one) — so this is additive, not a break.
- **Curated-memory dedup-on-add (CM1)** — `ICuratedMemoryStore.AddAsync` gains an opt-in `dedup` bool: when
  true the add is idempotent on the (kind, content, task, scope) identity (returns the existing id, writes no
  second row — mirroring `IMemoryStore.RememberAsync`), so a consumer can write a fact idempotently without a
  pre-`ListAsync`+compare. Default (false) keeps the deliberate-catalog always-insert behavior. Across
  InMemory/SQLite/Postgres (null-safe identity match via `IS` / `IS NOT DISTINCT FROM`).
- **Curated-memory `scope` filter on `ListAsync` (CM2)** — `ICuratedMemoryStore.ListAsync` gains a strict-
  equality `scope` filter (the optimize/admin pass: "all notes for ONE scope, incl. disabled"); null = no
  filter (unchanged). Across all three backends.

### Fixed
- **Default `ProcessRunner` hosts `.ps1` launcher shims on Windows (PR1)** — a `.ps1` launcher (some Windows
  CLIs ship one) can't be exec'd directly by CreateProcess; the runner now resolves it (preference
  `.cmd` → `.exe` → `.ps1`) and hosts it via `powershell -NoProfile -ExecutionPolicy Bypass -File`, rather than
  failing with a Win32Exception. The `.cmd`/`.exe` resolution and BOM-less UTF-8 streams were already in place
  — so the common Windows CLI shims now work out of the box, and a BYO `IProcessRunner` is only needed for a
  genuinely different launch policy (sandbox, remote, custom encoding).

### Docs
- **New `.claude/knowledge/generic-library.md`** — the discipline for turning a consumer-specific request
  ("app X needs Y") into app-agnostic library surface (Core interface / adapter option / BYO seam), with red
  flags and the current backlog as worked examples. Registered in `RULES_INDEX.md`.

## 0.29.3 — 2026-07-23

The 0.29.1–0.29.3 patch series: consumer-driven generic gaps (TASKS.md Part 11 · Part 12) plus CLI-runner
hardening (the `StreamLinesAsync` large-prompt deadlock, then buffered inactivity/dead detection). All
additive; public surface grew (`ApiSurface` baselines updated) — no removals, existing calls
source-compatible. One seam signature grew: the buffered `IProcessRunner.RunAsync` gained an optional
`maxDuration` parameter (calls stay source-compatible; a BYO `IProcessRunner` implementation must add the
parameter to its override) — see Fixed, buffered dead detection.

### Added
- **Opt-in memory-prune cron job (Part 15)** — `builder.AddMemoryPruneJob(cron, olderThan?, taskKey?)`
  registers a durable-job handler that calls `IMemoryStore.PruneAsync` on a cron schedule: background GC
  that reclaims storage from cold/expired `(taskKey, scope)`s that on-write eviction never revisits. Lyntai
  owns the prune work; the app owns the pump (drives `IJobScheduler`/`IJobRunner` — no self-run timer, per
  the "no host" boundary). Idempotent; call it more than once for several schedules.
- **App-configurable memory retention (Part 14)** — `IMemoryStore` size management is now a
  `MemoryRetentionPolicy` (`LyntaiOptions.MemoryRetention` / `ConfigureMemory(...)` / `LYNTAI_MEMORY_*`),
  mirroring the configurable `RoutingPolicy`: a per-scope count cap with **FIFO or LRU** eviction, a default
  TTL, a per-scope size (character) budget, and presets (`CountCap` / `TimeToLive` / `SizeBudget` /
  `Composite` / `Manual`). Eviction is a single pure `MemoryEviction.Survivors` helper shared by all three
  backends (InMemory / SQLite / Postgres). LRU adds a `last_accessed_at` column (migration `202607220002`,
  `ADD COLUMN` + backfill — the SQLite FTS update-trigger is scoped to `content` to avoid churn). The default
  reproduces the historical 500-entry FIFO cap; `MemoryCapPerScope` now proxies it (source-compatible).
- **Curated memory `task` + `scope` (CM1)** — `CuratedMemory` gains optional nullable `Task`/`Scope`;
  `ICuratedMemoryStore` gains `ForCompositionAsync(task, scopes, enabledOnly)` (enabled entries whose task
  matches or is null, and whose scope is null/empty or ∈ scopes; an EMPTY `scopes` disables scope filtering)
  plus a `task` strict-equality filter on `ListAsync`/`AddAsync`. `CuratedMemorySections` gains the shared
  `AppliesTo` predicate and a `(task, scopes)` filter on `Compose`. New migration **`202607220001`** adds
  nullable `task`/`scope` to `lyntai_curated_memory` on SQLite + Postgres (a separate `ADD COLUMN` migration,
  not a fold, since the table shipped in 0.28; no backfill — null = "applies everywhere", so existing rows
  are unchanged). Across InMemory/SQLite/Postgres.
- **`IConversationStore` count + keyset paging (G3)** — `CountThreadsAsync()` and `ListThreadsPageAsync(limit,
  after)` (cursor is the last thread of the previous page; same `created_at DESC, id DESC` order, stable across
  same-timestamp ties). Default interface methods (BYO impls keep working) with efficient `COUNT(*)` / keyset
  overrides on all three backends.

### Fixed
- **Buffered CLI completion uses INACTIVITY-based dead detection, not a wall clock (Part 1)** — the buffered
  path (`ProcessRunner.RunAsync`, driving `ClaudeCliProvider.CompleteAsync`) applied a single wall-clock
  timeout over the whole call, so a slow-but-ALIVE turn (a big prompt, a long tool loop) was killed exactly
  like a dead/stalled one — a consumer couldn't tell "working" from "hung," and raising the wall-clock just
  delayed the false kill. `RunAsync` now treats `timeout` as an **inactivity window**: it reads stdout in
  chunks and re-arms the clock on each, so the child is killed only after the window elapses in **true
  silence** (a streaming/tool-looping child keeps resetting it) — the same discipline `StreamLinesAsync`
  already used. A new **absolute `maxDuration`** backstop bounds a child that never stalls but never finishes;
  `ProcessResult.TimeoutKind` (`Inactivity` vs `MaxDuration`) says which fired, and `CompleteAsync` surfaces
  the distinction in the timeout `Detail`. `ClaudeCliProvider` passes the resolved timeout as the window and
  `MaxProviderTimeout` (raised to the window if a consumer budget exceeds the ceiling) as the backstop.
  **Seam note:** `IProcessRunner.RunAsync` gained an optional `maxDuration` parameter — callers are
  source-compatible, but a BYO `IProcessRunner` must add the parameter to its override.
- **`StreamLinesAsync` no longer deadlocks on a prompt larger than the OS pipe buffer** — the streamed CLI
  runner (`ProcessRunner.StreamLinesAsync`) used to `await` the FULL stdin write and close stdin **before**
  starting the stdout read loop. A child that emits stdout before draining stdin (e.g. `claude
  --output-format stream-json`, which prints its startup / MCP handshake first) then deadlocked on a large
  prompt: the parent blocked filling the stdin pipe while the child blocked filling the stdout pipe the
  parent hadn't begun draining — the turn never started and the call hung to its timeout (a consumer's agent
  loop would silently time out or fall back to a non-LLM path). The stdin write now runs **concurrently**
  with the read loop (its outcome observed after the loop), so stdout drains as stdin is fed — matching
  `RunAsync`'s read-first ordering. Internal behavior only; public surface unchanged.
- **`ClaudeToolCalls.FilePathOf` now reads `notebook_path`/`path` (G1)** — checks `file_path`, then
  `notebook_path` (NotebookEdit), then `path`, so an edit-tracker built from the agent stream no longer
  silently misses NotebookEdit (or any `path`-arg tool) writes.
- **Agent-session `FinalText` falls back to assistant text (G2)** — when a run ends with assistant text but an
  empty/absent terminal `result` (truncation / older CLI / provider variant), both the claude adapter's
  `SessionEnded.FinalText` and the generic `RunAsync` fold (accumulated `TextDelta`s) fall back to the
  assistant text instead of `""`, so consumers that treat empty as failure don't spuriously fail. The fold
  backfills only for SUCCESSFUL terminals — a timed-out/failed run keeps an empty `FinalText` (it is not
  dressed up as a partial success; `Verdict`/`IsError` still report the truth).

## 0.29.0 — 2026-07-20

Part 7 (app-owned storage adoption) + Part 8 (generic/sustainable review sweep) + Part 9 (storage feature
toggles) + Part 10 (actor/mailbox durable jobs).

### Changed
- **Generic typed-event conversation store (Part 7 · P2)** — a conversation is now modelled as a typed
  multi-kind event stream (text / tool-call / tool-result / usage / thinking / phase / error), not only
  role/text chat turns — so an agent transcript or a tool-loop run persists through the same surface, and a
  complex external event log fits without a bespoke schema. The enriched `ChatMessage` is
  `(Id, ThreadId, Seq, Kind, Payload, Metadata, CreatedAt)`: `Id` is a store-generated **GUID** handle;
  `Seq` is the **1-based per-thread** sequence (external event-stream schemas key on `(thread_id, seq)`);
  `Kind` is the event/message type (a role for a plain chat turn; `Role`/`Content` kept as read-only chat
  aliases); `Payload` the body (text or JSON); `Metadata` optional **per-message** JSON. `ChatThread` gains
  optional opaque `Metadata` (thread-level JSON state) with `IConversationStore.SetThreadMetadataAsync` +
  a `metadata` arg on `CreateThreadAsync`. **Add your own additional info without forking the store** via a
  new `IConversationEnricher` DI collection (`AddConversationEnricher<T>` / factory) — Lyntai owns the LLM
  storage, and each registered enricher is invoked after a thread/message write to persist the app's own
  info in its own store (auto-wired by `EnrichingConversationStore` only when an enricher is registered).
  **Breaking (pre-1.0):** `ChatMessage.Id` changes `long`→`string` (GUID); message columns become
  `id(TEXT)/thread_id/seq/kind/payload/metadata/created_at` (was `id(INTEGER)/thread_id/role/content/
  created_at`); threads gain a `metadata` column; the message index is now `UNIQUE(thread_id, seq)`
  (migrations edited in-place, pre-release — no data migration). `AppendMessageAsync` is
  `(threadId, kind, payload, metadata=null, ct)` (the store assigns Id + Seq). All three backends
  (SQLite / InMemory / Postgres).
- **App-owned storage direction (Part 7 · P3)** — settled the design: **Lyntai owns and manages the LLM
  storage schema** (its `lyntai_*` tables + migrations); an app adds its ADDITIONAL INFO via the record
  `metadata` fields and the `IConversationEnricher` seam (above), rather than pointing Lyntai at its own
  tables (which would force the app to manage schema versions). An app that genuinely needs its own backend
  still registers its own domain-store impl (a full BYO — see the `TryAdd` registration change). The
  earlier "configurable table names" direction was dropped as contrary to this.
- **App-owned cortex KV (Part 7 · P1)** — the cortex KV key namespaces are now configurable, so an app can
  point Lyntai's prompt/model overrides straight at its OWN existing keys — no prefix-translating shim, no
  duplicated rows. `PromptRegistry` and `KeyValueModelRoutingStore` take an optional `keyPrefix` ctor
  argument, surfaced on the builder as `LyntaiOptions.PromptKeyPrefix` / `LyntaiOptions.ModelKeyPrefix`.
  Defaults are UNCHANGED (`lyntai.prompt.` / `lyntai.model.`), so existing consumers are unaffected.
  **Breaking (pre-1.0):** the public `KeyPrefix` const on both stores is renamed to `DefaultKeyPrefix`; the
  effective prefix is now the instance `KeyPrefix` property.
- **KV backing table renamed `lyntai_app_config` → `lyntai_kv`** — it is Lyntai's own key→value store
  (prompt/model overrides, scheduler next-run, secret vault), never the *application's* config; the old name
  was a carry-over that read backwards for a library table. Applied in-place to the existing migration
  (pre-release — no data migration). **Breaking (pre-1.0)** for anyone reading the raw table.

### Tests
- **Dapper DateTimeOffset-handler parity pinned (Part 8 · R15)** — the SQLite + Postgres factories each
  register a `DateTimeOffsetHandler` into Dapper's PROCESS-GLOBAL registry (whichever static ctor runs last
  wins process-wide), documented as "must stay identical." Added a Docker-free test asserting the two
  handlers `Parse`/`SetValue` identically across a battery of inputs, so a silent drift is caught the moment
  one is edited (the handlers are now `internal` + `InternalsVisibleTo(Lyntai.Tests)`).
- **Cross-backend storage parity (Part 8 · R5)** — Postgres integration tests no longer false-green: they
  were `if (!pg.Available) return;` (PASS when Docker is absent), now `[SkippableFact]` + `Skip.IfNot` (via
  `Xunit.SkippableFact`) so a Docker-less run reports them SKIPPED, not passed. Extracted backend-agnostic
  shared contracts for `IKeyValueStore` / `IConversationStore` / `IMemoryStore` / `ITraceStore` /
  `IPromptVersionStore` (joining the existing Score/Job/CuratedMemory contracts) and run InMemory + SQLite +
  Postgres through them, replacing Postgres's ad-hoc re-implementations — so the in-memory test double can't
  green-light semantics the SQL stores don't reproduce. Genuinely backend-divergent behavior (memory recall
  ordering / multi-word matching — bm25 vs recency/substring) is deliberately kept OUT of the shared
  contracts as backend-specific tests (tracked as R19).

### Docs
- **Scheduler is single-process (Part 8 · R20)** — documented on `IJobScheduler` that exactly one scheduler
  process must drive the pump: unlike the job runner (N instances via atomic claim), the scheduler's
  read-due → enqueue → persist-next-run sequence is not a compare-and-swap, so two scheduler processes on a
  shared KV store would each fire every schedule once. The runner fleet can still be N; the idempotent-handler
  guidance is the backstop. (A CAS `SetNextAsync` was deferred — it needs an `IKeyValueStore` interface
  change across all backends.)
- **Env-override reference completed (Part 8 · R18)** — the durable-jobs family (`LYNTAI_JOBS_LEASE_SECONDS`
  / `_POLL_SECONDS` / `_MAX_ATTEMPTS` / `_BACKOFF_SECONDS` / `_DEFAULT_CONCURRENCY` / `_MAX_STEP_LOG`) and the
  `LYNTAI_DEFAULT_MODEL` alias were read by `ApplyEnvOverrides` but missing from the `LyntaiOptions` XML-doc
  list + README; added them (plus the cache/budget/rate-limit/tool-loop vars the README had omitted).
- **Semantic `RememberAsync` throw contract + model-swap behavior documented (Part 8 · R16)** — made
  explicit that `ISemanticMemory.RememberAsync` SURFACES failures (deliberately asymmetric with the
  fail-open `RecallAsync` — a silently-lost write is worse than a throw; the orchestrator already guards its
  own call), and that after an embedding-model swap the vector stores degrade gracefully (in-memory/SQLite
  rank a dimension-mismatched row last; pgvector rejects it) so a reindex is required. (A persistent
  per-collection dimension stamp was deliberately not added — it would contradict the intentional
  graceful-degradation design and needs an `IVectorStore` change; the stores already handle the mismatch.)
- **Version-drift reconciliation + guard (Part 8 · R7)** — refreshed the README `## Status` (was stuck at
  v0.15, now v0.28.5 with the full feature arc); relocated the agent-session (Part 6) entries from
  "Unreleased" into a `## 0.28.5` section (with 0.28.2–0.28.4 consolidated) so Unreleased reflects only the
  not-yet-released work; and added `node devtools/dev.mjs doctor` (a `pack` pre-check) that fails if the
  README Status version ≠ `VersionPrefix`, so a shipped nupkg can't advertise a stale version.
- **`ITraceService` is the BYO / app-driven persisted-trace API (Part 8 · R4)** — clarified (XML-doc +
  README) that Lyntai's batteries-included flows do NOT auto-populate a `RunTrace`; the automatic
  observability path is the OpenTelemetry `Activity` spans on the `Lyntai.Llm` / `Lyntai.Agents` sources.
  Use `ITraceService.Begin`/`Record` when you want your own durable, step-shaped run history.

### Added
- **`AddRateLimit` warns when it resolves to no effective limit (Part 8 · R21b)** — calling `AddRateLimit()`
  with all-default options (global `PermitsPerSecond=0` and no per-consumer rate) silently throttled nothing.
  It now logs a warning at front-door resolution (after env overrides are applied) pointing at the setting to
  fix, mirroring the intent of the pre-registered-client guard — while still serving (a no-op passthrough, so
  a limit raised later via env still takes effect). Only the built-in token bucket is checked; a BYO
  `IRateLimiter` owns its own effectiveness.
- **Typed `IRefusalMatcher` seam (Part 8 · R21b)** — a structured alternative to the stringly-typed
  per-request `LlmRequest.RefusalPattern` regex. Register matchers with `AddRefusalMatcher<T>()` / instance /
  factory; the refusal-screening front door runs every one on an Ok reply's text (after the central patterns
  + the request pattern) and surfaces the reply as `Refused` (no fallback) if any returns true. A matcher
  keys off the whole request (consumer/model/language) as well as the text, and a throwing matcher fails open
  (logged + ignored). **Breaking (pre-1.0):** `RefusalScreeningLlmClient`'s constructor gains an optional
  `IEnumerable<IRefusalMatcher>` before the logger (only affects direct positional construction — it's a
  front-door internal, normally wired by `AddLyntai`).
- **Reverse MEAI bridge parity — tools / json-schema / multimodal / tool turns (Part 8 · R21b)** — consuming
  Lyntai `AsChatClient()` (the reverse `IChatClient` bridge) now maps the full request surface the forward
  bridge already did: `ChatOptions.Tools` → `LlmRequest.Tools`, a JSON-schema `ResponseFormat` →
  `LlmRequest.JsonSchema`, image `DataContent`/`UriContent` → `LlmMessage.Attachments`, and assistant
  `FunctionCallContent` / `FunctionResultContent` turns → tool-call / tool-result messages. The response
  completes the round-trip: a reply's native `ToolCalls` surface back as `FunctionCallContent` (with a
  `ToolCalls` finish reason), so an MEAI app can drive tool-calling *through* Lyntai. `JsonArgs` gains a
  `Parse` companion (JSON string → arg dict); the forward bridge's private copy now delegates to it too.
- **`Lyntai.Text.JsonArgs` — shared reflection-free tool-arg serializer (Part 8 · R21b)** — the
  boxed-primitive/`JsonElement`/`JsonNode` → JSON switch that the MCP tool-host (`ToolFunction`) and the MEAI
  provider bridge (`ExtensionsAiProvider`) each carried a private copy of is now one public helper in Core
  (`JsonArgs.ToNode` / `JsonArgs.Serialize`), so the two adapters can't drift on how a `3` vs `"3"` is
  serialized. Public (not `InternalsVisibleTo`-shared) — it's the primitive any custom tool bridge wants.
- **`TraceStep.Sequence` + `TraceStep.OffsetMs` (Part 8 · R21b)** — a run-trace step now carries an explicit
  0-based timeline ordinal (`Sequence`) and its wall-clock offset from the run start in ms (`OffsetMs`),
  stamped by the recorder at `Record` time (using its injectable clock) instead of the timeline relying on
  the store's insertion order. Persisted + ordered-by on all three backends (`offset_ms` column folded into
  the existing trace migration, pre-release; `seq` already existed). Additive — both default to 0 on a
  hand-built step.
- **Durable-job partition keys — actor mailboxes (Part 10 · A1)** — `JobSpec`/`EnqueueAsync` gain an optional
  `partitionKey`: jobs sharing a `(lane, partitionKey)` run **one-at-a-time in FIFO (enqueue) order** (an
  actor mailbox), while different keys run in parallel up to the lane's concurrency. Enforced in the atomic
  claim on all three backends (a candidate with a partition is claimable only if no live-leased Running
  sibling exists; a Pending one additionally requires no Running sibling at all — a stale/crashed Running is
  *reclaimed* first, keeping its slot — and must be the earliest available Pending of the partition; priority
  still orders across partitions). `partitionKey = null` is unchanged behavior. Verified on InMemory, SQLite,
  and Postgres (live container). Builds on the existing durable persistence + atomic claim + crash-resume.
- **Storage feature toggles (Part 9 · F1)** — every storage domain is individually enable/disable-able via a
  `[Flags] StorageFeature` (KeyValue / Conversation / Memory / Score / Trace / PromptVersion / Jobs /
  Governance / CuratedMemory / All): `UseSqliteStorage(path, StorageFeature.Score | …)` /
  `UsePostgresStorage(conn, …)` register only the selected domains' stores AND migrate only their tables — a
  disabled feature lands **no `lyntai_*` table** and registers no store (its null-tolerant consumers skip it;
  a direct `GetRequiredService` throws — the startup signal that a disabled feature is being used). Selective
  migration is tag-driven: each migration carries `[Tags(nameof(StorageFeature.X), StorageFeatures.AllTag)]`;
  `All` runs one pass, a subset one pass per feature. Default (`All`) is the historical behavior. The Postgres
  monolithic `InitialSchema` was split into per-feature migrations for parity (pre-release). Verified on both
  backends against a real Postgres container.
- **Scoring read/aggregate/export on `IScoringService` (Part 8 · R17)** — `AggregateAsync` / `ExportAsync`
  (and per-session `GetAsync`) lived only on `IScoreStore`, forcing a dashboard to inject the storage
  interface and reach past the service seam. They're now on `IScoringService` too (delegating to the store,
  empty when none) — inject the service, not the store, mirroring how `ITraceService.GetAsync` wraps its store.
- **`IDbConnectionFactory.OpenAsync` (Part 8 · R12)** — an async open added NOW (as a default-interface
  method delegating to `Open()`, so it's non-breaking for existing implementers) because adding it to the
  interface after 1.0 would break every implementer. The built-in SQLite + Postgres factories override it
  with a genuinely async open (over the driver's `OpenAsync` + pragmas), so a store can stop blocking a
  threadpool thread on connect — matters most for the networked/pooled Postgres backend.
- **Public front-door decorator seam (Part 8 · R11)** — `LyntaiBuilder.AddFrontDoorDecorator(order, factory)`
  is now public, so an app can fold its OWN cross-cutting `ILlmClient` decorator (PII redaction, request
  logging, a bespoke cache) over the base client along the SAME ordered chain as the built-in governance
  decorators — instead of pre-registering a whole `ILlmClient` (which trips the governance guard). The
  built-in fold orders are exposed as public consts (`RateLimitDecoratorOrder`=5, `BudgetDecoratorOrder`=10,
  `CacheDecoratorOrder`=20) so a custom decorator can position relative to them.
- **`LlmVerdict.Unsupported` (Part 8 · R9)** — a distinct verdict for a capability/transport gap (e.g. a
  native tool call that streaming can't carry — use `CompleteAsync`), previously overloaded onto `Refused`.
  It surfaces like `Refused` (no fallback/cooldown — another candidate has the same limitation; mapped to
  `FallbackAction.Surface` in the default `RoutingPolicy`), but is distinct so telemetry/scorers don't
  conflate a capability gap with a content-policy refusal. The OpenAI-compatible + MEAI streaming providers
  now emit it for the deferred stream-native-tool-calls case.

### Fixed
- **More low-priority nits (Part 8 · R21b)** — the agentic tool loop's native path now preserves any prose
  the model emitted alongside its tool calls (`LlmMessage.AssistantToolCalls` carries content) instead of
  dropping it; added a reflection guard test asserting every `LlmRequest` field is either hashed into the
  response-cache key or consciously excluded (catches a future field that would cause silent cache
  collisions); documented that `ISecretAccessPolicy` gates reads only (writes/enumeration are the
  admin/provisioning path — wrap the vault to gate them).
- **Low-priority nits batch (Part 8 · R21, partial)** — `InMemoryJobStore.ListAsync` now uses an ordinal
  `Id.ToString()` tiebreak to match the SQL stores' TEXT ordering (was `Guid.CompareTo`); `OutcomeScorer`'s
  magic `Extra["error"]` key is exposed as `OutcomeScorer.ErrorKey`; the `LlmScorerBase` judge SYSTEM
  preamble is now an overridable `JudgeSystemPrompt` (was a hardcoded English literal); and doc gaps closed
  (`CompleteJsonAsync` retry double-charges/never cache-hits; `ClaudeCommand.Tokenize` is double-quote-only).
  The more involved nits are tracked as a follow-up (R21b).
- **Curated-list ordering parity across backends (Part 8 · R19)** — the Postgres curated `ListAsync` sorted
  `kind` under the DB locale collation while SQLite uses its default BINARY (byte-ordinal), so the two could
  order differently. Postgres now `ORDER BY kind COLLATE "C"` (byte-ordinal) to match. The memory-recall
  ordering (SQLite bm25 relevance vs Postgres/InMemory recency) is an inherent semantic divergence — kept
  documented + asserted-divergent via the R5 backend-specific tests rather than forced to converge.
- **ClaudeCli warns instead of silently dropping `LlmRequest.Tools` (Part 8 · R14)** — the CLI provider
  doesn't consume request-level tool declarations (`SupportsToolCalls`=false; tool-calling goes through the
  MCP provisioner), so a caller that put tools on the request + routed to `claude-cli` had them dropped with
  no diagnostic. It now logs a warning naming the count + the correct path (the ClaudeCli.Mcp provisioner).
- **Envelope vault zeroizes the unwrapped DEK (Part 8 · R13, crypto)** — `EnvelopeSecretVault` unwrapped the
  master DEK and handed it to `AesGcmSecretProtector` (which clones it) but never scrubbed its own copy, so
  the plaintext key lingered on the managed heap until GC (the transient recovery KEK was already zeroed —
  this closes the same window for the longer-lived DEK). It now `CryptographicOperations.ZeroMemory`s the
  DEK at the single `BuildInner` choke point every unwrap path funnels through.
- **Verdict classifier: extensible + reaches `ContextWindowExceeded` on typed exceptions (Part 8 · R8)** —
  `LlmVerdictClassifier.FromException` now scans the full inner-exception chain, so a typed provider
  exception (e.g. an MEAI "prompt too long") that wraps the real detail in an inner exception classifies as
  `ContextWindowExceeded` (was flattened to `Failed`, defeating the big-context fallback). Added a
  consumer-extensibility seam `AddErrorTextMatcher(Func<string, LlmVerdict?>)` (returns a disposable
  registration) consulted before the built-in English patterns — so an app can teach the classifier a
  non-English provider's phrasing or a bespoke error code without editing Core.
- **SQLite memory dedup is now atomic (Part 8 · R6)** — `SqliteMemoryStore.RememberAsync` did
  UPDATE-then-INSERT with no unique constraint, so two concurrent `RememberAsync` of the same
  `(task, scope, content)` could both fall through the UPDATE and INSERT duplicate rows. Added a
  `UNIQUE(task_key, scope, content)` index (`ux_lyntai_memory_dedup`, replacing the non-unique
  `(task_key, scope)` index whose prefix it subsumes) and switched to `INSERT … ON CONFLICT DO UPDATE` —
  matching `PostgresMemoryStore`'s atomic upsert. The AFTER UPDATE trigger keeps the FTS index in sync.
- **Response-gate `Replace` redacts the whole reply (Part 8 · R3, security)** — the output gate scans a
  reply's `Text` + `Detail` + `ToolCalls`, but a `Replace` outcome only rewrote `Text`, leaving denied
  content in `ToolCalls`/`Detail` to pass through un-redacted (`GuardedLlmClient` and the rail's re-threading
  to later guards). A response `Replace` now also clears `ToolCalls` and `Detail` — the replacement text is
  the whole sanitized reply.
- **Guards now cover the agent tool loop (Part 8 · R2, security)** — `ToolLoop` gated nothing: only the
  chat orchestrator's initial user message + final answer passed the rail, so with `UseTools` on, a denied
  term in a model-emitted tool call's `ArgumentsJson`, or an exfil through a tool observation, bypassed the
  jail. `IGuardRail` gains `InspectToolCallAsync` / `InspectToolResultAsync` (default methods that reuse the
  existing request/response guards — no new per-guard surface), and `ToolLoop` gates each tool call's args
  (before execute) + observation (before feeding it back). A guard Block aborts the loop with a `Refused`
  verdict; a Replace rewrites the args / redacts the observation. Wired via DI; no guards registered → no-op.
- **BYO storage impl now actually wins (Part 8 · R1)** — the SQLite and Postgres storage packages registered
  every domain store with plain `AddSingleton`, so an app that registered its OWN impl BEFORE
  `UseSqliteStorage`/`UsePostgresStorage` was silently clobbered — contradicting the README's "anything you
  register wins (defaults use `TryAdd`)". The domain-store registrations now use `TryAddSingleton` (matching
  `Lyntai.Storage.InMemory`), so a pre-registered app impl wins regardless of call order — the BYO-backend
  escape hatch the app-owned-storage design (P3) relies on.

## 0.28.5 — 2026-07-19

Part 6 — the agentic **self-driving-agent session** primitive (0.28.2–0.28.4 were the cortex/scoring
adoption tail + patch re-releases; consolidated here).

### Added
- **Agentic self-driving-agent session** — a generic primitive for gating an agent that drives its OWN
  tool loop out-of-process (the `claude` CLI now; a future Codex/Gemini-CLI/OpenAI-Responses adapter
  reuses the surface unchanged), distinct from `IToolLoop` (where Lyntai drives the loop). Neutral surface
  in Core `Lyntai.Agents`: `IAgentSession.StreamAsync` yielding an `AgentStreamEvent` transcript
  (`SessionStarted`/`TextDelta`/`Thinking`/`ToolCall`/`ToolResult`/`UsageLive`/`UsageFinal`/`SessionEnded`),
  an `AgentToolPolicy` (ReadOnly plan gate vs Write execute gate), an opaque `ResumeToken` (resume across a
  human gate), and `AgentSessionOptions`/`AgentSessionResult`. **Both consumption doors:**
  `StreamAsync` (live transcript) and the `RunAsync(onEvent)` extension (folds to `AgentSessionResult`),
  mirroring `ILlmProvider.StreamAsync`/`CompleteAsync`. The `claude` adapter
  (`Lyntai.Providers.ClaudeCli`): `ClaudeAgentSession` + `ClaudeAgentOptions` (`--settings` scope-guard
  hooks, `--mcp-config`/`--allowedTools` for an app-hosted MCP server, read-only/write tool policy,
  `--resume`), `ClaudeAgentArgs`, `ClaudeToolCalls.FilePathOf`, and `AddClaudeCliAgentSession()`. Prompt
  over stdin only; diagnosable termination (a no-output run is never silent). Design:
  `local/superpowers/specs/2026-07-19-agent-session-design.md`.
- **`LyntaiOptions.ResolveTimeout(int?)`** — a per-call-seconds timeout overload (value clamped to
  `MaxProviderTimeout`, else the global `ProviderTimeout`), shared by the request path and the agent
  session.
- **`LlmScorerBase` applicability skip hook** (0.28.3) — a scorer can opt out of a given context.

## 0.28.1 — 2026-07-18

Consumer-driven adoption gaps — makes Lyntai's **cortex + scoring** genuinely adoptable (a real app can
retire its own scoring framework + model tuning with no regression) and adds a **per-request timeout**.
Additive only (new overloads / opt-in / default-interface members) — no breaking change.

### Added
- **Per-request timeout override** — `LlmRequest.TimeoutSeconds` (+ a per-consumer
  `LyntaiOptions.TimeoutByConsumer` map) let one long call — e.g. a CLI-agent run driving many steps —
  carry a bigger budget without inflating every short call. `LyntaiOptions.ResolveTimeout` (request >
  consumer-map > "default" > global `ProviderTimeout`), clamped to `MaxProviderTimeout`
  (env `LYNTAI_MAX_TIMEOUT_SECONDS`); honored by all four providers.
- **Score store: upsert + aggregate + export** (`IScoreStore`) — `SaveAsync` now UPSERTs on
  `(session, scorer)` (re-scoring replaces, not accumulates; new `UNIQUE` merged into the score
  migration), plus `AggregateAsync` (per-scorer AVG+COUNT → `ScorerAggregate`) and `ExportAsync`
  (flat `(session, scorer, score)` dump → `ScoreExportRow`) for the eval dashboard + tuning datasets.
- **Dry-run scoring** — `IScoringService.EvaluateAsync(ctx, persist: false)` scores without writing rows
  even when a store is wired (a preview/tuning path).
- **Per-scorer judge model** — `LlmScorerBase` exposes overridable `Model` + `Consumer`, so a cheap judge
  can route to a cheap model per scorer (was hardcoded to the default + `"scoring"`).
- **Applicability skip on `LlmScorerBase`** — a `protected virtual bool Applies(ScoreContext)` (default
  true) checked before the judge call, so a conditional judge (e.g. "faithfulness" applies to a plan, not a
  code-edit turn) returns null WITHOUT spending tokens instead of scoring every context.
- **Live per-consumer model routing** — opt-in `AddLiveModelRouting()` registers an `IModelRoutingStore`
  (KV-backed) the router + cache read each call, so an admin model retune takes effect WITHOUT a restart
  (`lyntai.model.<consumer>`; precedence: explicit → live → configured default). `ResolveModel` gains a
  `liveOverride` overload.
- **Prompt-override validation** — `IPromptRegistry.ValidateOverride(default, candidate)` returns the
  `{placeholders}` a candidate would drop (empty = valid), so an admin save-flow rejects a bad override up
  front instead of relying on `RenderAsync`'s silent runtime fall-back.
- **`IScorer.Description`** (optional default-interface member) for an admin "list scorers" view; documented
  the `ScoreContext.Extra` domain-dimension pattern.

## 0.28.0 — 2026-07-18

Adds a **portable, recoverable secret vault** and **job admission control / pause**, and lands the
review-follow-up backlog (a second multi-agent code review). New package **`Lyntai.Secrets.Dpapi`**;
public-surface additions to `Lyntai.Core` (envelope vault, `IJobAdmissionController`, `JobStatus.Paused`,
live job progress, curated memory) and the three storage backends (`PauseAsync`/`ResumeAsync`, progress
reporting, `ICuratedMemoryStore`) — see below.

### Added
- **DEK-envelope secret vault** (`Lyntai.Core`) — a Lyntai-managed data-encryption key instead of a BYO
  key. `SecretKeyEnvelope` generates a random 256-bit DEK that all secrets are AES-256-GCM encrypted
  under, and wraps the DEK **two ways**: a *machine wrap* (sealed by an injected `ISecretProtector` — the
  fast path, no passphrase on the same host) and a *recovery wrap* (a KEK derived PBKDF2-SHA256 from a
  one-time recovery key — the portability path). `EnvelopeSecretVault` drives the lifecycle:
  `GenerateMasterKeyAsync()` (once, returns the recovery key to record out-of-band), auto-init via the
  machine wrap, and `RecoverAsync(recoveryKey)` on a new host (re-binds the DEK, so later reads take the
  fast path). A machine that can't unseal the machine wrap throws `SecretRecoveryRequiredException` until
  recovered. Wire with `builder.AddEnvelopeSecretVault(machineProtector)`.
- **`Lyntai.Secrets.Dpapi`** (new package) — `DpapiSecretProtector` (Windows DPAPI via
  `System.Security.Cryptography.ProtectedData`, user- or machine-scoped, optional entropy) and
  `builder.AddDpapiSecretVault(...)`, which wires the envelope vault with DPAPI as the machine-binding
  protector: secrets sealed to this Windows host at rest, recoverable off-machine via the recovery key.
  Windows-only at runtime (guarded with a clear `PlatformNotSupportedException`); the envelope crypto
  stays portable in Core, so non-Windows hosts use an AES-GCM protector via `AddEnvelopeSecretVault`.
- **Job admission control + `Paused` state** — `IJobAdmissionController` (default admit-all) is consulted
  by the runner per lane *before* it claims, so an app can throttle lanes by external signals (GPU/CPU
  load, a maintenance window) without Lyntai knowing about them; a held lane's jobs stay Pending (a throw
  is treated as "hold"). Register with `AddJobAdmissionController`. Separately, `JobStatus.Paused` with
  `IJobQueue`/`IJobStore` `PauseAsync`/`ResumeAsync` administratively holds a single Pending job out of the
  claimable set (no schema change — status is TEXT) across all three backends.
- **Live job progress + step reporting** — `JobContext.ReportProgressAsync(done, total, stage)` and
  `ReportStepAsync(message)` let a handler surface live status a UI can read WHILE the job runs (new
  `JobRecord.Progress`/`Total`/`Stage`/`StepLog` + `IJobStore.ReportProgressAsync`/`ReportStepAsync`,
  fenced by the worker id, not lease renewals). The step log is a capped JSON array (`JobStepLog.Parse`/
  `Append` → `JobStep`); `JobContext` also exposes the prior snapshot (`Progress`/`Steps`/…) so a resumed
  handler sees what it already reported. New `lyntai_job` columns folded into the jobs migration
  (pre-release; SQLite + Postgres). InMemory mirrors it.
- **Per-request refusal pattern** — `LlmRequest.RefusalPattern` (a case-insensitive regex) surfaces an
  otherwise-`Ok` reply whose text matches as `Refused` (no fallback) — a caller-supplied check (e.g. a
  per-language "I can't help") on top of the central patterns. Applied by `RefusalScreeningLlmClient`, the
  always-on OUTERMOST front-door layer, so a cached hit is re-screened too; malformed patterns fail open.
- **Curated memory catalog** — `ICuratedMemoryStore` (across InMemory/SQLite/Postgres): a hand-managed
  catalog of `CuratedMemory` entries grouped by `Kind`, each individually enable/disable-able (`Enabled`)
  and editable (`UpdateAsync` with COALESCE semantics) with a `Source` note — distinct from the automatic,
  bounded, dedup/TTL remember/recall *log* (`IMemoryStore`). `CuratedMemorySections.Compose` renders the
  enabled entries into per-kind prompt sections. New `lyntai_curated_memory` table (migration
  `202607180003`, SQLite + Postgres).

### Documented (Sonora-adoption recipes)
- The **"rate-limit → surface"** recipe for single-provider adopters
  (`ConfigureRouting(p => p.On(RateLimited, Surface))` + the `ExemptSoleCandidate` note) — knowledge doc +
  README.

### Fixed
- **Security — denylist guard bypassed via tool calls/attachments** — `DenylistGuard` scanned only message
  text, so a jailed term in a tool-call name/arguments or an attachment URI slipped through. It now scans
  tool-call segments and attachment URIs on the request, and `reply.ToolCalls` on the response.
- **Durable-job poison-pill unbounded on crash-before-run** — a job whose attempts already exceeded
  `MaxAttempts` (e.g. repeatedly claimed then crashed) is now dead-lettered at claim time instead of
  running again.
- **Response cache collided across models** — `ResponseCacheKey` now folds the *effective* (resolved)
  model, so the same request routed to different models no longer serves a cross-model cached reply.
- **Usage-tracker consumer key was case-insensitive** — `InMemoryUsageTracker` now keys consumers
  ordinally (case-sensitive), matching the SQL trackers, so `"App"` and `"app"` bill separately.
- **Semantic recall now fails open** — if the vector backend throws mid-recall, `SemanticMemory.RecallAsync`
  logs and returns no hits (caller cancellation still propagates) rather than failing the whole request.
- **Router misclassified a provider's own cancellation** — a provider that throws
  `OperationCanceledException` for its *own* reasons mid-stream now falls over to the next candidate
  instead of aborting the request; only the caller's cancellation still propagates.
- **In-memory job-claim tiebreaker diverged from SQL** — `InMemoryJobStore` breaks a same-priority,
  same-`available_at` tie by the id string (ordinal), matching the SQL stores' `ORDER BY …, id`.

### Documented
- The soft budget cap's **concurrency overshoot bound** (in-flight calls, not "one past"), the job
  scheduler's **at-least-once** enqueue-then-advance window, the required **constant-time compare** for
  secret/token equality in an `ISecretAccessPolicy`, and the cross-backend memory-recall divergence.
  Corrected the 0.27.1 dimension-mismatch note (in-memory scores 0 since 0.27.2, only Postgres throws).

### Hardening (round-2 review of the new surface)
- **Concurrent step-log reports could lose a step on the SQL job stores** — `ReportStepAsync` is a
  read-modify-write on `step_log`; two concurrent reports from one handler could interleave (InMemory was
  already safe under its lock). Serialized with a per-store lock on both SQL backends.
- **Secret-envelope KDF downgrade / non-crypto exception** — the recovery PBKDF2 iteration count was honored
  from the (possibly tampered) envelope unbounded, and `0` threw `ArgumentOutOfRangeException`. Added a hard
  `MinRecoveryIterations = 100_000` floor enforced at load and at the KDF, as a `CryptographicException`.
- **Envelope `version` was written but never enforced** — a future format opened by this build now throws
  instead of silently misparsing; the transient recovery KEK is zeroed after use.
- **Config + polish** — `JobOptions.MaxStepLog` (env `LYNTAI_JOBS_MAX_STEP_LOG`) makes the step-log cap
  configurable; `CompleteJsonAsync` reuses `JsonExtract.IsValid`; documented that `ICuratedMemoryStore.ListAsync`
  kind-ordering isn't ordinal-stable across backends (the composed prompt re-sorts, so it's stable).

### Refactor (behavior-preserving)
- Consolidated the duplicated "extract a JSON object from an LLM reply, then parse it" scaffolding into
  `JsonExtract.TryParseObject`/`IsValid`; split the ~100-line `AddLyntai` composition root into one focused
  helper per feature area. No behavior change (only the two new `JsonExtract` methods touch the surface).

## 0.27.2 — 2026-07-18

Follow-up hardening from a full-codebase multi-agent code review (45 agents; 35 candidates, 19 refuted by
the review's own verifier). No public API change.

### Fixed
- **Streamed native tool call misclassified as a host failure** — a `StreamAsync` response that was a tool
  call (no text) ended as `Failed` in both the OpenAI-compatible provider (`finish_reason=tool_calls`) and
  the MEAI bridge (`FunctionCallContent`), which cooled down a perfectly healthy host. It now surfaces
  `Refused` (no fallback/cooldown) pointing the caller at `CompleteAsync`. (Full streaming tool-call
  *delivery* stays deferred — the `LlmChunk` streaming contract carries no tool-call payload.)
- **Secret vault: a corrupt/truncated at-rest blob now fails as `CryptographicException`** — `Unprotect`
  used to leak a `FormatException`/`ArgumentOutOfRangeException` from base64 parsing or span slicing;
  callers can now catch one exception type for all at-rest corruption (base64, too-short, or tampered).

### Changed
- **`InMemoryVectorStore` tolerates a dimension mismatch (scores it 0) instead of throwing** — so
  `IVectorStore` behaves consistently across the in-memory / SQLite backends (a stray wrong-dimension row,
  e.g. from a prior embedding model, ranks last rather than sinking the whole search).
- **`DenylistGuard` scans each message directly** (short-circuiting on the first hit) instead of
  allocating a whole-transcript join per request — cheaper on long tool-loop transcripts.

### Reviewed, kept by design
- Incrementing a job's attempt count on a stale-lease reclaim is deliberate poison-pill protection (a
  crash-looping job is bounded by `MaxAttempts`); long handlers renew the lease by checkpointing. The
  per-job cancel poll, the tool-loop's defensive message snapshot, and a few small duplicated helpers were
  judged not worth the churn/risk.

## 0.27.1 — 2026-07-18

Consolidation / hardening pass over v0.16–v0.27 (a three-way adversarial review). No public API change —
all fixes are internal/behavioral.

### Fixed
- **Rate limiter: a cancelled wait now refunds its reserved permit** — a caller that bailed during
  `await Task.Delay(wait)` used to leave the bucket decremented, so a burst of cancellations throttled
  legitimate callers for slots no request ever used.
- **Postgres vector store: a faulted lazy schema no longer bricks the store** — a transient failure on the
  first `CREATE EXTENSION`/`CREATE TABLE` was cached forever (every later call re-threw). It now retries on
  the next call.
- **Cron: inverted/empty ranges are rejected** — `5-3`, `70/5`, `10-40` (out-of-range) parsed cleanly and
  produced a schedule that silently never fired (slipping past `AddCronSchedule`'s eager validation). They
  now throw `FormatException`.
- **Scheduler: an impossible-but-parseable cron (e.g. Feb 30) is quarantined per-schedule** — its
  `Next()` throw no longer aborts the whole tick (skipping later schedules) or spins every poll.
- **Front-door decorators are idempotent** — calling `AddResponseCache`/`AddUsageBudget`/`AddRateLimit`
  twice no longer stacks a second decorator (two rate limiters sharing the singleton would double-charge
  permits).
- **A pre-registered `ILlmClient` + a decorator now throws at composition** instead of silently dropping
  cache/budget/rate-limit governance.
- Postgres response-cache eviction gained a `cache_key` tiebreaker (deterministic trim, matching SQLite);
  `SemanticMemory`'s task+scope separator is now a plain-ASCII `(char)0x1f` constant (was a raw control
  byte in the source); scheduler caches are `ConcurrentDictionary`.

### Known edge cases (documented, not fixed)
- The **pgvector** store can surface a DB error for a **zero-magnitude or non-finite embedding vector**
  (pgvector's `<=>`/parser reject them), where the brute-force in-memory/SQLite stores return a 0 score.
  Real embedders don't emit these for non-empty text. A **dimension mismatch** (e.g. after changing
  embedding models without reindexing) throws in the Postgres store; the in-memory and SQLite stores
  tolerate it (score 0 — in-memory was changed to tolerate in 0.27.2, see above). Either way, reindex on
  a model change.

## 0.27.0 — 2026-07-18

Running-job cancellation — a job that's currently executing can now be stopped (before, only Pending jobs
cancelled). Cooperative: a cancel request sets a flag the runner polls; it cancels the handler's token, and
a handler that honors the token stops. Across all three backends.

### Added
- **`IJobQueue.CancelAsync(id)`** — the single front-door cancel: a Pending job is cancelled outright, a
  Running one has cancellation *requested*.
- **`IJobStore.RequestCancelAsync`** (flag a Running job) + **`CancelRunningAsync`** (the runner marks it
  Cancelled, fenced by worker); **`JobRecord.CancelRequested`**. The runner links a per-job token, polls the
  store (`Jobs.PollInterval`) for the flag, and on seeing it cancels the handler's token → the handler
  stops → the job becomes Cancelled. A cancel already set on a reclaimed (stale-lease) job is honored
  without re-running it. `Replay` clears the flag.

### Breaking (pre-1.0)
- `JobRecord` gains a trailing optional `CancelRequested`; `IJobStore` gains `RequestCancelAsync` /
  `CancelRunningAsync` (custom implementers must add them). The `cancel_requested` column was folded into
  the Jobs migration (pre-release consolidation) — no new migration.

### Notes
- Cancellation is cooperative — a handler must honor its `CancellationToken` to actually stop. Latency is
  up to one `Jobs.PollInterval`.

## 0.26.0 — 2026-07-18

Cron expressions for job schedules — recurring jobs can now run on a real cron schedule, not just a fixed
interval. Dependency-free (a hand-rolled 5-field parser; no cron NuGet pulled into Core).

### Added
- **`AddCronSchedule(name, lane, type, payload, cron, priority)`** — schedule a job on a cron expression.
  The expression is validated at composition (a bad one throws in `AddLyntai`, not silently at tick time).
- **`CronExpression`** (`Parse` / `Next`) — a 5-field UTC cron: `*`, values, ranges `a-b`, steps `*/n` /
  `a-b/n` / `n/step`, comma lists, day-of-week 0–6 (Sunday=0 or 7), the standard day-of-month/day-of-week
  OR rule, and the macros `@hourly @daily @midnight @weekly @monthly @yearly/@annually`.
- `JobSchedule` now carries `Cron` (alongside `Interval`); the scheduler uses the cron's next occurrence
  when set — missed slots still coalesce (the cron's next-after-now skips them).

### Breaking (pre-1.0)
- `JobSchedule.Interval` is now `TimeSpan?` (was `TimeSpan`) and a trailing `Cron` field was added — set
  exactly one of interval/cron. Source-compatible for the existing interval overloads; the positional
  ctor/deconstruct arity changed. Both are normally built via the builder methods.

## 0.25.0 — 2026-07-18

Recurring job scheduling — the last big v0.14-deferred job feature. Register an interval schedule and the
scheduler enqueues a job every interval, durably.

### Added
- **`AddJobSchedule(name, lane, type, payload, every, priority)`** (and a `JobSchedule` overload) — a
  recurring job. **`IJobScheduler`** drives it: `TickAsync` enqueues the due schedules and advances them;
  `RunAsync` loops on `Jobs.PollInterval`. The app owns the pump (host-free), same as the runner.
- Next-run time is **persisted via the key-value store** (keyed by schedule name), so a restart resumes the
  cadence instead of re-anchoring; with no `IKeyValueStore` wired it falls back to in-memory. No new storage
  domain / migration — it reuses `IKeyValueStore`.
- **Missed slots coalesce** into a single enqueue (a ticker that was down doesn't replay a burst); the first
  run waits one interval (no fire-on-startup); a non-positive interval is skipped, not spun.

### Notes
- Interval-based for now (cron expressions are a future enhancement — they'd need a cron parser). Scheduling
  requires durable jobs (the queue throws without a storage backend).

## 0.24.0 — 2026-07-18

Durable-job priorities + a dead-letter queue — two of the deferred v0.14 job features. Across all three
backends (InMemory / SQLite / Postgres), pinned by the shared store contract.

### Added
- **Priorities** — `JobSpec.Priority` (and `IJobQueue.EnqueueAsync(lane, type, payload, priority)`). The
  claim now picks by `priority DESC, available_at, id` — higher runs first within a lane. The claim index
  is recreated to lead with priority (migration `M202607180003`).
- **Dead-letter queue** — exhausted transient retries now go to a new terminal `JobStatus.Dead` (instead of
  a silent `Failed`), which is **inspectable and replayable**: `IJobStore.DeadLetterAsync` /
  `ReplayAsync`, surfaced on the front door as `IJobQueue.ListDeadAsync` / `ReplayAsync`. `Replay` requeues
  a Dead (or Failed) job — Pending, attempts reset, error cleared, available now. The runner dead-letters
  on exhaustion (telemetry outcome `dead`, Error span status); an explicit `JobOutcome.Fail` still → `Failed`.

### Breaking (pre-1.0)
- `JobStatus` gains `Dead`; retries-exhausted jobs are now `Dead`, not `Failed` (an explicit `Fail`
  outcome and the no-handler path stay `Failed`). `JobSpec`/`JobRecord` gain a trailing optional
  `Priority` (source-compatible; positional deconstruct/ctor arity changed). `IJobStore` gains
  `DeadLetterAsync`/`ReplayAsync` (custom implementers must add them).

## 0.23.0 — 2026-07-18

Postgres backends for the governance + semantic-memory seams, mirroring v0.22's SQLite ones — and the
vector store uses **pgvector** so similarity search runs in the database, not brute-force in the app.

### Added (`Lyntai.Storage.Postgres`)
- **`UsePostgresResponseCache()`** — `PostgresResponseCache` (`IResponseCache`): reply JSON + `timestamptz`
  expiry, eviction on write. Persistent and shareable across processes on the same db.
- **`UsePostgresUsageTracking()`** — `PostgresUsageTracker` (`IUsageTracker`): per-consumer rows,
  incremented in place; global total is a `SUM`.
- **`UsePostgresVectorStore()`** — `PostgresVectorStore` (`IVectorStore`) over **pgvector**: the cosine
  `<=>` operator + SQL `ORDER BY … LIMIT k` do the top-k in the database (only the k nearest rows come
  back, vs. loading a whole collection into the app). `ISemanticMemory` persists unchanged.
- Migration `M202607180002_Governance` adds `lyntai_response_cache` / `lyntai_usage`.

### Notes
- **`UsePostgresStorage` does NOT require pgvector.** The vector store creates its `vector` extension +
  `lyntai_vector` table LAZILY on first use (needs rights to `CREATE EXTENSION vector`, or a DBA enabling
  it once) — so only `UsePostgresVectorStore` pulls in pgvector, not the whole storage layer.
- The pgvector column is an unbounded `vector` (dimension-agnostic) and unindexed — the search is exact (a
  sequential scan with pgvector's operator, SQL-side top-k). An ANN index (hnsw/ivfflat, needs a fixed
  embedding dimension) is a future enhancement.
- The Postgres test container image is now `pgvector/pgvector:pg16` (a superset of postgres:16) so the
  vector store's live tests run; all other Postgres tests are unchanged. Tests skip without Docker.

## 0.22.0 — 2026-07-18

Persistent SQLite backends for the governance + semantic-memory seams. The cache, usage tracker, and
vector store shipped with in-memory defaults (in Core); this backs them with SQLite so they survive a
restart — all behind the same interfaces, opt-in, no change to the decorators or `ISemanticMemory`.

### Added (`Lyntai.Storage.Sqlite`)
- **`UseSqliteResponseCache()`** — `SqliteResponseCache` (`IResponseCache`): reply JSON + expiry, eviction
  on write (prune expired, then trim oldest beyond `MaxEntries`). The cache survives restarts.
- **`UseSqliteUsageTracking()`** — `SqliteUsageTracker` (`IUsageTracker`): one row per consumer,
  incremented in place; the global total is a `SUM` across rows — so a usage budget isn't reset every
  deploy.
- **`UseSqliteVectorStore()`** — `SqliteVectorStore` (`IVectorStore`): persistent semantic-memory vectors
  (JSON float arrays), brute-force exact cosine loaded per collection. Plug it in and `ISemanticMemory`
  persists unchanged.
- Migration `M202607180002_Governance` adds `lyntai_response_cache` / `lyntai_usage` / `lyntai_vector`.

### Notes
- These `AddSingleton` over the Core in-memory `TryAdd` defaults (win regardless of call order). Each needs
  the connection factory + schema from `UseSqliteStorage`, so call that first.
- The SQLite vector store is brute-force (not indexed) — persistent and fine to some thousands of vectors
  per collection; a dedicated vector backend (pgvector) is the path for larger corpora. Rate limiting stays
  in-memory by design (a shared limiter is a distributed-cache concern, not SQLite) — its `IRateLimiter`
  seam remains the extension point.

## 0.21.0 — 2026-07-18

Client-side rate limiting — the third front-door governance decorator, completing the trio with response
caching (cost/latency) and usage budgeting (spend): cache · budget · **rate limit** (throughput). All
compose on the same ordered decorator chain.

### Added
- **`AddRateLimit([configure])`** — throttles front-door calls with a token bucket. Over the rate a call
  waits up to `MaxWait`, then is refused (a `RateLimited` reply / an Error stream chunk) without hitting a
  provider. Global rate via `RateLimitOptions` (`PermitsPerSecond` / `Burst` / `MaxWait`) with optional
  per-consumer rates (`ConsumerRate`); also `LYNTAI_RATELIMIT_PERMITS_PER_SECOND` / `_BURST` /
  `_MAX_WAIT_SECONDS`.
- **`IRateLimiter`** (the seam) with the built-in **`TokenBucketRateLimiter`** (continuous refill,
  reservation-based waits, injectable clock). Register your own before `AddRateLimit` for a
  distributed/shared limiter.
- A `lyntai.ratelimit.refusals` counter (tagged by consumer) on the `Lyntai.Agents` meter.

### Composition
- Fold order is now **cache (outer) → budget → rate-limit (inner) → client**, so a **cached hit spends
  nothing** — no budget accounting and no rate-limit permit; the rate limiter throttles only real provider
  calls. Order is deterministic regardless of the order the decorators were added.

## 0.20.0 — 2026-07-18

Semantic memory is now wired into the chat path — the composer and orchestrator use it automatically when
embeddings are registered, closing the "opt-in only" gap from v0.19.

### Changed
- **Hybrid memory recall in `MemoryPromptComposer`** — when an `ISemanticMemory` is present (embeddings
  registered), the composer leads the "Learned facts" section with meaning-based hits, then fills in
  lexical `IMemoryStore` entries, deduped by content and bounded by the same char budget. Fail-open across
  both sources: an outage in either yields whatever the other returned. Lexical-only behavior is unchanged
  when no embedder is wired.
- **`ChatOrchestrator` dual-writes memory** — a remembered exchange is written to both the lexical store
  and semantic memory (when wired), so the next turn's hybrid recall can find it by meaning. Both writes
  are fail-open.
- **Semantic memory is registered only when an embedder is** (`AddEmbeddings`) — absent one, `ISemanticMemory`
  isn't in the container, so the composer/orchestrator resolve null and skip it cleanly (no per-turn throws).

### Breaking (pre-1.0)
- `MemoryPromptComposer` and `ChatOrchestrator` constructors take an added optional `ISemanticMemory?`
  parameter (source-compatible for named/DI use; binary signature changed). Both are normally DI-resolved.

## 0.19.0 — 2026-07-18

Semantic memory — meaning-based recall to complement the lexical memory store. Facts are remembered by
their embedding and recalled by cosine similarity to a query, so retrieval finds relevant memories even
without keyword overlap. Consistent with Lyntai's shape: the app brings the embedding model, Lyntai owns
the recall machinery, and the vector backend is a swappable seam.

### Added
- **`IEmbedder`** (`Lyntai.Embeddings`) — the app-provided embedding model (BYO: an OpenAI/Ollama
  embeddings endpoint, a local model, …), a batch `EmbedAsync` primitive + a single-text convenience.
  Registered with **`builder.AddEmbeddings(...)`**.
- **`ISemanticMemory`** (`Lyntai.Memory`) — `RememberAsync` / `RecallAsync(…, k, minScore)` / `ForgetAsync`,
  scoped by (taskKey, scope) like the lexical store; re-remembering identical content dedups. Auto-wired
  when an embedder is registered; a call throws a clear error if none is.
- **`IVectorStore`** (the vector-persistence seam) with the built-in brute-force **`InMemoryVectorStore`**
  (exact cosine, zero-dependency). Register your own before `AddLyntai` to back recall with pgvector /
  sqlite-vec / a vector DB — the recall logic is unchanged.

### Notes
- The in-memory vector store is exact (brute-force) — fine for up to some thousands of entries per scope;
  for larger corpora or persistence across restarts, plug in a real vector backend via `IVectorStore`.
- First cut: no per-entry TTL on semantic memory (the lexical store keeps that); `ForgetAsync` clears a
  whole scope. Composer/orchestrator integration stays opt-in (call `ISemanticMemory` directly) for now.

## 0.18.0 — 2026-07-18

Usage budgeting — cost/token governance on the front door, the natural companion to the response cache.
Meters spend and refuses further calls once a cap is reached. Same shape as caching: a decorator over the
single `ILlmClient` front door with a swappable accounting seam.

### Added
- **`AddUsageBudget([configure])`** — registers the built-in `InMemoryUsageTracker` and decorates the
  front door with a `BudgetedLlmClient` that records each call's usage and refuses (a `Refused` reply / an
  Error stream chunk, **without** hitting a provider) once the applicable total reaches a cap. Global caps
  via `BudgetOptions` (`MaxCostUsd` / `MaxTokens`) with optional per-consumer overrides
  (`ConsumerBudget`); also `LYNTAI_BUDGET_MAX_COST_USD` / `LYNTAI_BUDGET_MAX_TOKENS`.
- **`IUsageTracker`** (the seam) — accumulates token/cost totals per consumer + globally; query spend
  (`Total`) or reset at a billing-window boundary (`Reset`) at runtime. Register your own before
  `AddUsageBudget` for persistent/shared accounting. `UsageTotals` is the snapshot record.
- A `lyntai.budget.refusals` counter (tagged by the cap hit) on the `Lyntai.Agents` meter.

### Changed
- **Front-door decorators now compose.** The cache/budget decorators are folded over the base client in a
  deterministic order (cache **outermost**), so enabling both works correctly regardless of the order they
  were added — in particular a **cached hit is free and never counts toward the budget**. (Previously each
  decorator wrapped a fresh base client, so a second one would have clobbered the first.)

### Semantics
- The cap is a **soft ceiling**: the applicable total is checked *before* each call, so the call that
  crosses a cap still runs (its cost isn't known until it returns) and the *next* one is refused.

## 0.17.0 — 2026-07-18

Read-through response caching on the front door — an opt-in decorator that turns identical repeated
completions into a stored hit, cutting cost + latency and making repeated runs deterministic. On-brand:
it wraps the single `ILlmClient` front door, so the whole library (tool loop, orchestrator, scorers,
pairwise judge) reads through it once enabled, and the cache backend is a swappable seam.

### Added
- **`AddResponseCache([configure])`** — enables caching. Registers the built-in
  `InMemoryResponseCache` (size-bounded, per-entry TTL) and decorates the front door with a
  `CachingLlmClient`. Tunable via `CacheOptions` (`Ttl` default 1h, `MaxEntries` default 1000) or
  `LYNTAI_CACHE_TTL_SECONDS` / `LYNTAI_CACHE_MAX_ENTRIES`.
- **`IResponseCache`** (the seam) — register your own before `AddResponseCache` for a persistent or
  shared backend (Redis, a distributed KV); the front door caches through it transparently.
- **`ResponseCacheKey.For(req)`** — a stable, length-framed SHA-256 over the output-determining request
  fields (messages incl. tool calls / tool-result ids / attachments, model, max tokens, temperature, JSON
  schema). Deliberately excludes `Consumer` (a routing/telemetry tag) so two consumers share a hit.
- A `lyntai.cache.requests` counter (result `hit`/`miss`) on the `Lyntai.Agents` meter.

### Semantics
- Cached: only clean `Ok` non-streaming completions. **Never** cached: streaming (delivered live),
  requests carrying native `Tools` (the tool loop is stateful and its tools can side-effect), and non-Ok
  replies (a transient failure must not stick). A non-positive `Ttl` disables storing entirely.

## 0.16.0 — 2026-07-18

Observability for the agentic subsystems. The GenAI telemetry (v0.2) covered the LLM call path; this
extends the same OpenTelemetry-native surface to the tool loop, durable jobs, and guards, so an agent run
shows up end-to-end in one trace/metrics backend alongside the `chat` spans.

### Added
- **Agentic telemetry** — a second source/meter, `Lyntai.Agents` (constants
  `LyntaiDiagnostics.AgentActivitySourceName` / `AgentMeterName`), separate from the `Lyntai.Llm` GenAI
  one because these aren't `gen_ai.*` operations. Subscribe with `AddSource("Lyntai.Agents")` /
  `AddMeter("Lyntai.Agents")`. Emits:
  - `tool_loop` spans (tags: consumer, mode = `none`/`native`/`prompt`, step count; Error status on a
    non-Ok verdict) with a child `execute_tool <name>` span per tool call, plus a
    `lyntai.tool.invocations` counter tagged by tool name + error flag.
  - `run_job <type>` spans (tags: lane, type, id, attempt, outcome; Error status on `failed`/`lost_lease`)
    with a `lyntai.jobs.processed` counter (lane + outcome) and a `lyntai.job.duration` histogram (lane).
  - a `lyntai.guard.decisions` counter (gate `input`/`output`, guard name, result `block`/`replace`).
  Nothing is emitted unless a listener is attached — the overhead without observability wiring is a few
  null/`Enabled` checks, matching the GenAI surface.

### Samples / tests
- **Playground now exercises the tool loop** (registers an inline `echo` tool and runs `IToolLoop` over
  the deterministic stub's new `TOOL_DEMO` protocol path) and **subscribes both telemetry surfaces**
  in-process, printing what fired. The `p1` e2e asserts the loop converges via a tool call and that every
  GenAI + agentic span/metric emitted — so the instrumentation is covered end-to-end, not just in units.

## 0.15.1 — 2026-07-18

Correctness + security fixes from a three-pass adversarial review of the v0.14–v0.15 code (the AES-GCM
crypto was reviewed and confirmed correct — fresh per-call nonce, proper layout, tamper detection).

### Fixed
- **Secret vault index collision** — a secret named `__names__` mapped onto the vault's internal index
  key and could corrupt/poison the name list. The index now lives outside the secret-name namespace.
- **Denylist guard bypass** — it scanned only `user` messages, so a denied term in a system/assistant/
  tool message (e.g. a tool result fed back mid-loop) slipped through. It now scans every message and the
  reply's error `Detail` too.
- **Guard rail Replace didn't compose** — a later guard saw the original text, not an earlier guard's
  rewrite. Replacements are now re-threaded so each guard inspects the current effective text.
- **Guarded client skipped non-Ok replies** — an error reply's `Detail` (stderr/HTTP body, which can echo
  content) bypassed the output gate. Every reply is now gated.
- **Job runner lane starvation** — under a global `MaxConcurrency` smaller than the sum of lane limits,
  the first lane monopolized the cap and others starved. Claiming is now round-robin across lanes (with a
  rotating start), and `ActiveLanes` is ordered deterministically.
- **Vision edge cases** — an attachment with neither inline data nor a URL now throws instead of sending
  an empty image URL; attachments on a non-`user` role are dropped (OpenAI rejects them) rather than sent.
- **Orchestrator re-persisted redacted input** — when the input gate rewrote (redacted) the message, the
  memory write stored the *raw* original, re-injecting it on the next recall. It now stores the redacted
  text.

### Docs
- Clarified the deliberate boundaries: the chat orchestrator's two gates cover the turn's entry + final
  answer (tool-loop intermediate turns aren't individually gated — use `GuardedLlmClient` for that);
  `ISecretAccessPolicy` gates reads only; `MaxConcurrency` bounds the per-pass batch; streaming applies
  only the input gate.

## 0.15.0 — 2026-07-18

The rest of the design §9 platform kit, in one release: guards, two-gate chat orchestration, a secret
vault, and vision/multimodal. All additive, all in `Lyntai.Core`.

### Added
- **Scope-guard / jail hooks** (`Lyntai.Guards`) — `IGuard` inspects an outbound request and/or inbound
  reply and can Allow / Block / Replace; `IGuardRail` runs the registered guards (first-non-Allow wins).
  A `DenylistGuard` jails named terms; `GuardedLlmClient` wraps the front door to gate every completion.
  Register via `builder.AddGuard<T>()`.
- **Two-gate chat orchestration** (`IChatOrchestrator` in `Lyntai.Agents`) — one guarded chat turn:
  **input gate** (guards) → memory recall into the prompt → the model *via the tool loop* → **output gate**
  (guards) → remember the exchange. Composes the guard rail, `IPromptComposer`, the tool loop, and memory;
  fail-open around the two gates. Injectable as a batteries-included entry point.
- **Secret vault + access gate** (`Lyntai.Secrets`) — `ISecretVault` (get/set/delete/list), encrypted at
  rest by an `ISecretProtector` (`AesGcmSecretProtector` = AES-256-GCM with a BYO 32-byte key; tamper-
  detecting), backed by the registered `IKeyValueStore` (persistent) or in-memory. An optional
  `ISecretAccessPolicy` gates reads (denied → `UnauthorizedAccessException`). Wire via
  `builder.AddSecretVault(key, policy)`.
- **Vision / multimodal** — `LlmAttachment` (inline bytes or a URL + MIME type) on `LlmMessage.Attachments`,
  with `LlmMessage.UserWithImage(...)` / `UserWithImageUrl(...)`. The OpenAI-compatible provider renders
  them as `image_url` content parts and the MEAI bridge maps them to `DataContent`/`UriContent`; text-only
  providers ignore them.

## 0.14.0 — 2026-07-18

Durable jobs (design §9): lanes + checkpoint/resume, built for running many agents in parallel with
proper concurrency control. New storage domain across all three backends + a runner. Additive.

### Added
- **Durable job store** (`IJobStore` in `Lyntai.Storage`, over a `lyntai_job` table) — enqueue a job
  (lane, type, JSON payload), a runner claims and runs it, the handler checkpoints, and a job whose
  worker crashed is reclaimed and **resumed from its last checkpoint**. The claim is a single atomic
  statement per backend (`UPDATE … RETURNING` on SQLite under the WAL single-writer; `… FOR UPDATE SKIP
  LOCKED …` on Postgres), so multiple workers coordinate without double-claiming. Writes are fenced by
  worker id (a lost lease is abandoned, not clobbered). Backends: SQLite, Postgres, InMemory (the
  Postgres claim proven under real-container concurrency).
- **Runner + handler seam** (`Lyntai.Jobs`) — `IJobHandler` (app work, keyed by type via
  `builder.AddJobHandler<T>()`; the **at-least-once / idempotent-from-checkpoint** contract is in its
  doc), `JobContext` (payload + checkpoint + `SaveCheckpointAsync`, which renews the lease), `JobOutcome`
  (Complete / Retry(delay) / Fail), `IJobQueue`, `IJobRunner`. Retries with backoff up to max attempts; a
  thrown handler is a transient retry.
- **Parallelism + control logic** — one `IJobRunner.RunOnceAsync` claims a bounded set across *all* lanes
  and runs them **concurrently** (true multi-lane parallelism), governed by per-lane limits
  (`JobOptions.LaneConcurrency`) and a global `MaxConcurrency` cap. Scale further by running several
  runner instances (one process or many) — the atomic claim hands each job to exactly one. **The app owns
  the pump** (`RunAsync` from your own `IHostedService`/loop) — Lyntai starts no background threads, so it
  stays host-free. Tuning on `LyntaiOptions.Jobs` + `LYNTAI_JOBS_*` env.
- Demonstrated end-to-end in the Playground (a checkpointing 2-step job over the same SQLite db).

## 0.13.1 — 2026-07-18

Correctness + resource-lifecycle fixes from an adversarial review of the v0.9–v0.13 tool-calling code
(two independent review passes). One small API refinement (`SupportsToolCalls` now takes the request).

### Fixed
- **Kestrel host / `WebApplication` leaks** — the CLI MCP host (`McpToolHost.StartAsync`) and provisioner
  (`McpCliToolProvisioner`) didn't dispose the started host if a later step threw (port-bind failure,
  temp-file write failure, cancellation). Both now dispose on any failure path.
- **`req.Tools` leaked into the prompt-fallback tool loop** — a caller-supplied `LlmRequest.Tools` was
  sent as native declarations *alongside* the JSON protocol prompt, so a partially-tool-aware model could
  emit a native tool-call turn the prompt path never parses. The prompt path now clears `Tools`.
- **Typed tool arguments were stringified** — the MEAI bridge and CLI tool-host serialized boxed CLR
  primitives (`3`, `true`) as JSON strings (`"3"`, `"true"`), so a tool with an `integer`/`boolean`
  schema got the wrong type. Primitives now keep their JSON type (reflection-free).
- **MCP tool results with only non-text blocks** (image/audio/resource) fed an *empty* observation back
  to the model. `McpToolset.ToText` now describes non-text blocks instead of returning "".
- **Capability-vs-routing mismatch** — `SupportsToolCalls` probed a candidate using its raw model while
  `CompleteAsync` resolved a per-consumer/request model, so under `ProviderAndModel` cooldown scope the
  loop could pick the native path while the router served a different (non-native) candidate, silently
  dropping tools. The probe now takes the `LlmRequest` and resolves the identical model/cooldown key
  (minor API change: `ILlmClient.SupportsToolCalls(req)` / `ILlmRouter.SupportsToolCalls(candidates, req)`).

### Security
- **The CLI tool-host now requires a per-call bearer token.** The localhost MCP endpoint *executes* the
  app's tools; a random token is generated per host, passed to the CLI via the `--mcp-config` headers,
  and required on every request (401 otherwise) — so another local process can't invoke the tools during
  the call window. (Loopback-only binding remains the primary mitigation.)

## 0.13.0 — 2026-07-18

Proper tool-calling for the **claude CLI** provider, plus a test-stability fix. Additive.

### Added
- **`Lyntai.Providers.ClaudeCli.Mcp`** — gives the claude CLI provider real tool-calling. The CLI runs
  its own agent loop and reaches custom tools only over MCP, so this hosts the app's registered
  `ITool`s as an **in-process, localhost-only HTTP MCP server** (Kestrel, ephemeral port, started and
  torn down per CLI call) and points `claude -p` at it via a temp `--mcp-config` + a `--settings`
  allow-list (`mcp__lyntai__*`, so only our tools run, non-interactively). Opt-in:
  `builder.AddClaudeCliProvider().AddTool(...).AddClaudeCliMcpTools()`; a completion routed to the CLI
  then lets its agent call the app's tools and returns the tool-informed answer.
  - A small Core seam (`ICliToolProvisioner` / `CliToolSession` in `Lyntai.Agents`) keeps the
    host/ASP.NET dependency out of the base `ClaudeCli` provider — the provider gains an optional
    provisioner and behaves exactly as before when the add-on isn't registered.
  - Each `ITool` is exposed via an invocable `AIFunction` (its own JSON schema, not delegate-inferred).
    Proven end-to-end by hosting the server and connecting with Lyntai's *own* MCP client (the exact
    thing the CLI does) — no real CLI needed for the core test; a gated `LYNTAI_LIVE_CLI_TOOLS` test
    covers the real binary.
  - **Note:** this is a deliberate, scoped exception to the library's "no server/no host" principle —
    an ephemeral localhost listener that exists only during a CLI call, isolated in this opt-in package.

### Fixed
- **Flaky router cooldown test** — the dead-host cooldown integration test depended on wall-clock timing
  (under a saturated parallel runner, call 1's subprocess spawn could outlast the cooldown before call 2
  ran). Rewritten to use `DeadHostTracker`'s injectable clock — fully deterministic. (No library change.)

## 0.12.0 — 2026-07-18

New package **`Lyntai.Tools.Mcp`** — expose a Model Context Protocol (MCP) server's tools to the tool
loop. Additive; new package only.

### Added
- **`Lyntai.Tools.Mcp`** (references `Lyntai.Core` + `ModelContextProtocol.Core`) — adapts each tool on
  a connected MCP server into a Lyntai `ITool`, so the whole MCP tool ecosystem becomes callable from
  `IToolLoop` (native or prompt path, same as any other tool).
  - `McpToolset.FromClientAsync(mcpClient)` lists the server's tools and wraps each as an `McpTool`
    (`ITool`); `builder.AddMcpTools(tools)` registers them into the tool collection. The **app owns the
    `McpClient`** (transport, connection, lifecycle — BYO, consistent with Lyntai's IoC seams); Lyntai
    only adapts. `McpTool` delegates the call through a `Func` seam so the SDK's concrete client stays
    out of the contract and the adapter is unit-testable.
  - Tool results flatten to the observation string the loop feeds back (text blocks joined, or
    structured content as JSON; `error:`-prefixed when the server flags an error).
  - Proven end-to-end against a real `@modelcontextprotocol/server-everything` over stdio (opt-in
    `McpLiveTests`, gated on `LYNTAI_LIVE_MCP`).

## 0.11.0 — 2026-07-18

Native tool-calling through the **MEAI bridge** — the follow-up deferred from v0.10. Now every
`Microsoft.Extensions.AI` `IChatClient` (OpenAI, Azure, Anthropic API, Ollama-via-MEAI, …) gets native
function-calling too, not just the OpenAI-compatible HTTP provider. Additive.

### Added
- **`ExtensionsAiProvider` bridges tools both directions.** `LlmRequest.Tools` map to declaration-only
  `AIFunctionDeclaration`s on `ChatOptions.Tools` (a `LyntaiToolDeclaration` — Lyntai's tool loop drives
  execution, so no invocable `AIFunction`/`FunctionInvokingChatClient` is used); the model's
  `FunctionCallContent` surfaces on `LlmReply.ToolCalls` (empty-content tool-call turn → `Ok` before the
  empty→Failed branch); tool-call/result turns map to `FunctionCallContent`/`FunctionResultContent`.
  `SupportsToolCalls => true`. Proven end-to-end through the tool loop with a scripted `IChatClient`.
- The bridge stays **trim/AOT-clean** (✅): the tool-argument round-trip uses `System.Text.Json.Nodes`
  (no reflection-based `JsonSerializer`).

## 0.10.0 — 2026-07-18

Native (structured) tool-calling — makes the v0.9 tool loop *actually work* over real provider
function-calling instead of only the prompt-based protocol. Additive; the contract additions keep every
existing `new LlmReply`/`LlmMessage` call site source-compatible.

### Added
- **Native tool-calling round-trip.** The model's tool calls now come back as structured data and tool
  results feed back through the contract:
  - `LlmToolCall(Id, Name, ArgumentsJson)`; `LlmReply.ToolCalls`; `LlmMessage.ToolCalls` +
    `LlmMessage.ToolCallId` with factories `AssistantToolCalls(calls)` / `ToolResult(id, content)`.
  - `ILlmProvider.SupportsToolCalls` (default-interface-method, default false),
    `ILlmClient.SupportsToolCalls` / `ILlmRouter.SupportsToolCalls(candidates)` — the loop asks the
    front door whether native tool-calling is available for the default routing (first live candidate)
    without ever seeing the candidate list.
  - **`OpenAiCompatibleProvider`** parses `tool_calls` from the response into `LlmReply.ToolCalls`
    (handling OpenAI's string arguments *and* Ollama's object arguments; synthesizing an id when Ollama
    omits one) and serializes assistant-tool-call turns + `role:"tool"` result turns in both the OpenAI
    and Ollama payloads. `SupportsToolCalls => true`.
- **`IToolLoop` now prefers native, falls back to prompt.** When the routing supports native tool-calling
  the loop sends tool declarations and acts on structured `ToolCalls` (parallel calls in one turn
  supported); otherwise it uses the v0.9 prompt protocol. Both paths execute the same app-registered
  `ITool`s, and unknown/throwing tools stay recoverable. Proven end-to-end against a real local Ollama
  (opt-in `OllamaToolCallLiveTests`, gated on `LYNTAI_LIVE_OLLAMA`).

### Deferred
- Native tool-calling through the **MEAI bridge** (`ExtensionsAiProvider`) — its `SupportsToolCalls`
  stays `false` for now (an argument dict↔JSON serialization spike + a `MapMessages` rewrite); a
  follow-up. Streaming tool-calls and ClaudeCli/Local native tools remain out of scope (they use the
  prompt fallback).

## 0.9.0 — 2026-07-17

First "platform kit" (design §9) capability: agentic tool-calling. Additive, all in `Lyntai.Core`.

### Added
- **Tool-calling loop** (`Lyntai.Agents`) — a provider-agnostic ReAct-style loop over the `ILlmClient`
  front door. `IToolLoop.RunAsync(req)` renders the registered tools into the prompt, asks the model to
  either call a tool or finish (a small JSON protocol: `{"tool":…,"arguments":…}` / `{"final":…}`),
  executes the chosen tool, feeds the observation back, and repeats until it finishes or the iteration
  budget is hit. Because it runs over the text contract (through `CompleteJsonAsync`), it works with
  **any** provider — CLI, HTTP, MEAI bridge, local — with no native tool-calling support required.
  - **`ITool`** — the executable-tool seam (`Name`/`Description`/`ParametersJsonSchema` mirror the
    existing `LlmTool`, plus `InvokeAsync`), registered into a DI collection via `builder.AddTool<T>()`
    / `AddTool(factory)` (the variation point — a tool is a new class + one registration).
  - **`FunctionTool`** — define a tool inline from a delegate, no class needed.
  - **`IToolRegistry`** — name-keyed (case-insensitive, first-wins) resolution over the tool collection.
  - Robust by construction: an unknown tool or a throwing tool becomes an `error: …` observation fed
    back to the model (it can recover) rather than an exception; a non-Ok LLM verdict (refusal, all
    candidates down) is surfaced as-is; a run that doesn't converge returns `Failed` with a reason.
  - Wired by default in `AddLyntai` (resolves with zero tools — it degenerates to one plain
    completion). Budget via `LyntaiOptions.ToolLoopMaxIterations` (default 8) /
    `LYNTAI_TOOL_LOOP_MAX_ITERATIONS`, or a per-call `RunAsync(req, maxIterations)` override.

## 0.8.0 — 2026-07-17

New provider package for in-process local inference. Additive — no changes to existing packages.

### Added
- **`Lyntai.Providers.Local`** — runs a local GGUF model in-process via LLamaSharp (llama.cpp), wired
  with `builder.AddLocalProvider(modelPath, …)`. No network, no API key, no external process; the
  model loads lazily and is reused, and generations are serialized (one local model, one at a time).
  It classifies to the same verdicts the router expects (produced answer → `Ok`; empty generation or
  a load/inference fault → `Failed` so the router falls over; inactivity → `Timeout`).
  - **Managed-only on purpose:** the package references `LLamaSharp` but *not* a backend, so it isn't
    nailed to one runtime — the consuming app adds the `LLamaSharp.Backend.*` (Cpu/Cuda/Vulkan/Metal)
    that matches its hardware. A missing backend surfaces as a `Failed` verdict on the first call
    (the router then falls over), not a startup crash.
  - Applies each model's own chat template (from its GGUF metadata) so instruct-tuned models get the
    prompt format they were trained on. Opt-in live tests gate on `LYNTAI_LIVE_LLAMA` +
    `LYNTAI_LLAMA_MODEL` (like the Ollama live tests), so the default run stays native-dependency-free.

## 0.7.1 — 2026-07-17

Correctness fixes from a high-effort multi-agent code review of the v0.3–v0.7 code. No API break
(one additive optional ctor param).

### Fixed
- **Critical: BYO HttpClient was disposed every call** — an app-supplied shared client threw
  `ObjectDisposedException` on the second request. Lyntai now disposes only clients it created.
- **Memory cap counted expired entries**, evicting live facts while keeping dead ones — the cap now
  evicts expired entries first (all three backends).
- **Memory dedup ranked by a stale id**, so a re-remembered fact recalled as old — recall and the cap
  now order by `created_at` (the refreshed value), honoring the "refreshes recency" contract.
- **Router recorded a dead-host failure per retry attempt** — `Retry(Failed, 2)` benched a host in one
  request; now one failure per request. Router streaming no longer leaks empty content chunks.
- **Dapper `DateTimeOffset` handler collision** between the SQLite and Postgres backends (process-global
  registry) — both handlers are now identical, so loading both is safe.
- **Postgres dedup race** (concurrent Remembers → duplicates) — now an atomic `INSERT … ON CONFLICT`.
- **`MigratingConnectionFactory` cached a transient migration failure forever** — now retries.
- **`ClaudeCliProvider.IsAvailable` bypassed a BYO `IProcessRunner`** — a custom (sandbox/remote) runner
  is now optimistically available so the router reaches it.

## 0.7.0 — 2026-07-17

Bring-your-own resources — inversion of control for the resource-lifecycle concerns. The app owns the
implementation; Lyntai provides the interface. All additive; the `ClaudeCliProvider` ctor now takes
`IProcessRunner` (source-compatible — `ProcessRunner` implements it).

### Added
- **`IProcessRunner`** — the process-spawning seam (default `ProcessRunner`). Register your own to own
  how the `claude` CLI is spawned (sandbox, custom shell, remote/audited execution).
- **BYO HttpClient** — `AddOpenAiCompatibleProvider` (and the presets) accept an optional
  `Func<IServiceProvider, HttpClient>`, so you supply your configured client (Polly, auth handlers,
  proxy, a named `IHttpClientFactory` client) and own its lifecycle.
- **BYO DB connection + schema** — `UseSqliteStorage`/`UsePostgresStorage` gain an
  `IDbConnectionFactory` overload (you own connection creation/pooling/lifecycle) and a `migrate: false`
  flag (you own the schema; Lyntai runs no migrations).
- **Provider presets** — `AddOpenAiProvider`, `AddOllamaProvider`, `AddOpenRouterProvider`,
  `AddAzureOpenAiProvider` — pre-configured defaults over the generic method. The BYO `ILlmProvider`
  path (`AddProvider`) stays open for anything bespoke.

## 0.6.0 — 2026-07-17

Second heavyweight backend + a real-endpoint provider test — the two items previously blocked on
infrastructure, now that a Postgres-capable Docker and a local Ollama are available. Additive.

### Added
- **`Lyntai.Storage.Postgres`** — a full PostgreSQL backend for every storage domain (Npgsql + Dapper
  + FluentMigrator). `lyntai_`-prefixed; memory recall uses `pg_trgm` (GIN trigram index) for ILIKE
  substring search including CJK substrings; `timestamptz` ↔ `DateTimeOffset`; dedup/TTL/cap/prune;
  `UsePostgresStorage(conn, migrateOnFirstUse)`. Integration-tested against a real container via
  Testcontainers (skips when Docker is unavailable). Proves the domain-interface seam holds for a
  heavyweight server DB — three backends now (SQLite, in-memory, Postgres).
- **Opt-in live Ollama test** — validates the OpenAI-compatible provider (Ollama flavor) against a
  real endpoint (completion with real usage, streaming, through the router). Gated on
  `LYNTAI_LIVE_OLLAMA`; the default run stays fast and dependency-free.

## 0.5.0 — 2026-07-17

Ecosystem & backends (roadmap v0.5) + v1.0 API-freeze groundwork. Additive; no behavioral change.

### Added
- **`Lyntai.Storage.InMemory`** — a zero-dependency in-memory backend for every storage domain
  (KV, conversation, memory with dedup/TTL/cap, score, trace, prompt-version). Useful standalone
  (tests, ephemeral/serverless, no file) and as the second real backend proving the domain-interface
  seam. Wired via `builder.UseInMemoryStorage()`.
- **Composite storage** — the mastra "one interface per domain, many backends" pattern expressed
  through DI: mix backends per domain (SQLite for most, in-memory for one) via a per-domain override
  (last registration wins); `UseInMemoryStorage()` uses `TryAdd` so it stands alone or backfills gaps.
- **Public-API baseline** (`ApiSurfaceTests`) — snapshots every packable assembly's public/protected
  surface against a checked-in baseline so API changes are deliberate (pre-1.0 visible in review;
  post-1.0 gate a major bump).
- **`docs/AOT.md`** — per-package trim/AOT status and the Dapper.AOT path for `Lyntai.Storage.Sqlite`.

## 0.4.0 — 2026-07-17

LLM-ops depth (the roadmap's v0.4). No behavioral change to existing paths; all additive except the
`IMemoryStore` signature (a `ttl` param + `PruneAsync`, pre-1.0).

### Added
- **Versioned prompt overrides** — `IPromptVersionStore` + SQLite impl: an audit trail for
  `lyntai.prompt.*` edits (author, monotonic versions, exactly one active) with history and rollback
  that re-activates an earlier revision without rewriting history. The registry renders the active
  versioned override (winning over the plain KV key), placeholder guard still applied.
- **Judge calibration** — `JudgeAgreement` (exact-agreement rate, mean absolute error, Pearson over
  two aligned score series) and `IPairwiseComparer` / `LlmPairwiseComparer` (which-is-better, with
  position-bias mitigation on by default — runs both orders, ties on disagreement).
- **Memory lifecycle** — dedup (remembering an identical fact refreshes rather than duplicates),
  per-entry TTL (expired entries excluded from every recall path), and `PruneAsync(taskKey?, olderThan?)`.
  `SqliteMemoryStore` takes an injectable clock for deterministic TTL tests.
- **Trace ↔ span bridging** — `RunTrace.TraceId` captures the ambient OpenTelemetry W3C trace id at
  `Begin`, persisted and round-tripped, so a stored run trace cross-references the distributed trace.

### Changed
- `IMemoryStore.RememberAsync` gains an optional `ttl`; adds `PruneAsync` (pre-1.0 interface change).
- Migrations 202607170006 (prompt versions), 202607170007 (memory TTL), 202607170008 (trace id).

## 0.3.0 — 2026-07-17

Routing & resilience depth (the roadmap's v0.3), plus a second independent audit pass (four
adversarial reviewers over the router, providers, storage, and cortex) — findings the 0.2.0 review +
221 tests missed.

### Added
- **Configurable `RoutingPolicy`** (`LyntaiOptions.Routing`, `LyntaiBuilder.ConfigureRouting`,
  `LYNTAI_RETRY_*` / `LYNTAI_COOLDOWN_SCOPE` env). The hard-coded §6 router switch becomes the
  *default* policy — every prior router test passes unchanged. Four routing items land at once:
  - **Per-verdict action** (`FallbackAction`: Advance / PenalizeAndAdvance / CooldownAndAdvance /
    Surface), overridable with `.On(verdict, action)`.
  - **Retry-then-advance** — `.Retry(verdict, n)` retries the *same* candidate on a transient fault
    (Failed/Timeout) before falling over; cooled/surfaced/context-window verdicts never retry the
    same host. Optional `RetryBackoff`. Applies to complete + streaming pre-content.
  - **Per-(provider, model) cooldown granularity** (`CooldownScope`) — a rate-limited model no longer
    benches its siblings on the same host. Default `Provider` (unchanged).
  - **Sole-candidate exemption** (default on, LiteLLM parity) — never bench the only candidate.
- **Deferred migrations** — `UseSqliteStorage(path, migrateOnFirstUse: true)` migrates lazily on the
  first store access (thread-safe) so DI composition does no I/O.
- **`bench/Lyntai.Benchmarks`** (BenchmarkDotNet, `dev.mjs bench`) — router overhead per attempt,
  FTS5 recall latency at 1k/10k/100k rows.

### Fixed (audit pass — no API breaks)
- **Streaming timeout is now an inactivity clock in every provider.** The ExtensionsAi and
  OpenAiCompatible streaming paths still armed a single wall-clock `CancelAfter` over the whole stream
  (0.2.0 fixed only the CLI/ProcessRunner path), so a slow-but-healthy stream or a slow consumer got
  killed. Both now re-arm per read and stop the clock while the consumer works.
- **Router won't commit a stream on an empty content chunk** — the commit gate requires non-empty text,
  so a third-party provider yielding an empty/role-only first chunk can't disable fallback.
- **`LYNTAI_MODEL_<CONSUMER>` env override is implemented** (was documented but silently ignored).
- **OTel cost + cache-read tokens are recorded** on the client span (were dropped despite the 0.2.0
  telemetry claim).
- **`CompleteJsonAsync`'s retry now differs from the first attempt** (feeds back the bad reply + a
  JSON-only instruction) instead of re-sending the identical request.
- **`AddLyntai` throws on a second call** instead of shadowing `LyntaiOptions` + duplicating providers.
- **`LlmVerdictClassifier` no longer treats a bare "unauthorized" as `AuthFailed`** (which cools the
  host) — it needs auth context, mirroring the 429 guard.
- **`MigrationRunnerService`** builds its connection string via `SqliteConnectionStringBuilder` (was raw
  interpolation) and sets WAL + `busy_timeout` before migrating.
- **`ConversationStore.ListThreadsAsync`** gets an `id DESC` tiebreaker (deterministic on `created_at`
  ties).
- **`MemoryPromptComposer`** bounds the appended section by a character budget, not just entry count.
- `ILlmRouter` XML doc corrected to the amended fallback semantics.

## 0.2.0 — 2026-07-17

Production-hardening release: everything surfaced by the multi-agent code review and the
2025–2026 best-practices research pass, plus the provider-shaped consumer API.

### Added
- **`ILlmClient`** — the front door: to a consuming app, Lyntai behaves like ONE LLM provider
  (complete/stream over a request; candidates, fallback, and cooldowns stay internal).
- **`AsChatClient()`** — the reverse MEAI bridge: consume a whole Lyntai composition as a
  `Microsoft.Extensions.AI.IChatClient`.
- **`CompleteJsonAsync`** — structured output per design §6: schema-constrained call, tolerant JSON
  extraction from prose/fences, one retry, else `Failed`. `LlmScorerBase` now builds on it.
- **`LlmVerdictClassifier`** — the one shared failure classifier (typed HTTP status first, then
  conservative text heuristics); replaces three drifting per-adapter copies.
- **`LlmVerdict.ContextWindowExceeded`** (advance without penalizing the host — the remedy is a
  larger-context candidate) and **`LlmVerdict.AuthFailed`** (immediate host cooldown + advance).
- **OpenTelemetry GenAI telemetry** — `ActivitySource`/`Meter` "Lyntai.Llm": `chat {model}` client
  spans with `gen_ai.*` attributes, `gen_ai.client.operation.duration`, `gen_ai.client.token.usage`,
  and `gen_ai.client.operation.time_to_first_chunk` (the streaming fallback point of no return).
- Packaging: XML docs, snupkg symbols, embedded sources, package tags, trim/AOT analyzers
  (`IsAotCompatible` everywhere except `Lyntai.Storage.Sqlite`, which opts out honestly over Dapper).
- Playground/e2e exercise streaming end-to-end.

### Changed — breaking
- **`RateLimited` semantics (design §6 amendment):** was circuit-break-hard-stop; now cools the
  host immediately (`DeadHostTracker.MarkDead`) and advances to the next candidate — a 429 is
  terminal for the host's window, not for the fleet. Surfaced only when every candidate is exhausted.
- `LlmScorerBase`/`RelevancyScorer` constructors take `ILlmClient` (was `ILlmRouter` + options).
- SQLite objects are prefixed `lyntai_` (tables, FTS, triggers, indexes, and the FluentMigrator
  version table) so `UseSqliteStorage` can safely target an existing application database.

### Fixed
- `ProcessRunner`: stdin written before the timeout was armed (unbounded hang); streaming timeout
  counted consumer dwell time (healthy streams killed); abandoned enumerators orphaned live CLI
  processes (now killed via try/finally).
- Content-filter verdicts: HTTP-200-with-empty-content and streamed `content_filter` both surfaced
  as `Refused` (never retried, never fallen back) instead of `Failed`/silent-`Final`.
- Zero-content HTTP/MEAI streams now yield `Error(Failed)` so the router can fall over, matching
  the non-streaming path and the CLI provider.
- Claude CLI: content without a terminal result event ends `Final`, not a spurious error; spawns
  from a neutral cwd (no host-project CLAUDE.md/hooks loaded into library calls).
- `http://localhost:11434/v1` (Ollama's OpenAI-compatible surface) detects the OpenAI flavor.
- SQLite `CommandTimeout` set deliberately (the driver's busy-retry loop is independent of
  `PRAGMA busy_timeout`).

## 0.1.0 — 2026-07-17

Initial implementation: the full `TASKS.md` sequence (phases 0–7). Core abstractions + fallback
router, SQLite storage with FTS5-trigram memory, claude-CLI / OpenAI-compatible / MEAI providers,
cortex layer (prompt registry, scorers incl. LLM judge, traces, memory composition), Playground,
devtools e2e harness, NuGet packaging.
