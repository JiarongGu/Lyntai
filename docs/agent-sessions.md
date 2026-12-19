# Agent sessions — an external agent running its own tool loop

How to drive the `claude` and `codex` CLIs, an Agent Client Protocol agent or a chat-completions endpoint as an
agent through `IAgentSession`: its doors, accounts, retries, pools and usage reading. The rest of the consuming
story is `docs/guide.md`.

## CLI-agent session vs `IToolLoop` (`IAgentSession`)

When the external agent drives its OWN tool loop out-of-process (the `claude` or `codex` CLI), use
`IAgentSession`: observe its transcript (`AgentStreamEvent`), gate it read-only (plan) or write (execute) with
`AgentToolPolicy`, and resume it across a human confirmation gate with its `ResumeToken` — live through
`StreamAsync`, or folded to a result through `RunAsync(onEvent)`. Choose `IToolLoop` instead when you supply
the tools and want Lyntai to call them.

<!-- compile-given: string cwd; -->
```csharp
services.AddLyntai(b => b
    .AddClaudeCliProvider()
    .AddClaudeCliAgentSession()          // registers IAgentSession → ClaudeAgentSession
    .UseDefaultCandidates("claude-cli"));

var session = sp.GetRequiredService<IAgentSession>();

// Session 1 — read-only PLAN gate, streaming door (observe live tool calls):
string? resumeToken = null;
await foreach (var e in session.StreamAsync(new ClaudeAgentOptions
    { Prompt = "Plan the refactor.", ToolPolicy = AgentToolPolicy.ReadOnly, WorkingDirectory = cwd }))
{
    if (e is SessionStarted s) resumeToken = s.SessionId;
    else if (e is ToolCall tc) Console.WriteLine($"tool: {tc.Name} → {ClaudeToolCalls.FilePathOf(tc)}");
    else if (e is SessionEnded se) Console.WriteLine($"plan verdict: {se.Verdict}");
}

// Human review / approval gate here …

// Session 2 — WRITE execute gate, resumed from session 1, result door:
var result = await session.RunAsync(new ClaudeAgentOptions
    { Prompt = "Apply the refactor.", ToolPolicy = AgentToolPolicy.Write, ResumeToken = resumeToken,
      WorkingDirectory = cwd });
Console.WriteLine($"done: {result.Verdict} — {result.FinalText}");
```

**Give the agent your app's own tools, on either backend**: `AgentSessionOptions.McpServers` takes
`AgentMcpServer.Stdio(name, command, args, env)` for a tool server shipped as a child process, or
`AgentMcpServer.Http(name, url, authToken)` for one already running, and each adapter renders the list in its
own CLI's vocabulary. Naming a server makes its tools reachable, not approved — claude still needs
`ClaudeAgentOptions.AllowedTools` for a headless run, and codex gates on `--sandbox`. A server that cannot be
rendered refuses the turn (`ProviderVerdict.Unsupported`, no process spawned) rather than being dropped, and
an `AuthToken` never reaches the command line.

**The codex session** (`AddCodexCliAgentSession()`) sits behind the same `IAgentSession`, and both
`Add*CliAgentSession` extensions also register keyed by their `id` (`"claude-cli"`, `"codex-cli"` by
default). What the codex mapping cannot do (`docs/DECISIONS.md` **D35**): a tool step arrives under codex's
own item type with codex's own payload, so switch on `ToolCall.Name`; `UsageLive`, `UsageFinal.Model`
and token-level deltas are never emitted, and `SessionEnded.Subtype` is null on a turn codex ran (only a turn
refused before the spawn carries one); `DisallowedTools` is logged as unhonoured (codex
gates on `--sandbox`, from `ToolPolicy` or `CodexAgentOptions.SandboxMode`); and `SystemPrompt` travels as a
leading block of the prompt.

**A turn's stream, completed.** One `StreamAsync` call is one turn, ended by its one `SessionEnded`; the
conversation is the resume token that event carries. Two events sit beside the older usage ones. `PlanUpdated`
is the agent's WHOLE plan as it now stands (claude's `TodoWrite` list, codex's `todo_list`), each replacing the
last; a turn with none means the door sent none. `UsageReading` holds nullable counts, a unit, a scope
(`Turn` or `Cumulative`) and the time the library read it, so a count a door never sends is `null`, which
`UsageFinal`'s `0` cannot say. Counts are the door's own and are not normalised across doors, so compare a
reading only with one of the same door and scope. Both doors read `Turn` from their terminal usage line;
claude's is the turn's total over every API call, and codex's scope is taken from its usage record and has not
been re-measured across a resumed conversation.

**Background work.** Claude's binary ends the work it backgrounded (a command left running, a subagent) when the turn
ends, so a `SessionEnded` does not mean that work finished. The Claude door yields `AgentTaskStarted` (the task id,
the agent's own kind word, a description, and the call that started it, which is the `ParentCallId` of a subagent's
calls), `AgentTaskUpdated` (the id and the status word the agent patched, uninterpreted: it is not an end) and
`AgentTaskEnded` (the id and the agent's status word, uninterpreted). A task still open at the result is
ended after the turn's one `SessionEnded`: read on past the terminal if you want its end, and a command the binary
killed after the turn may only ever be updated (`killed`), never ended, so a host that must close it takes its last
update. Codex and the ACP doors emit no `AgentTaskUpdated`. What to show of a task is yours.

**A subagent's words and life** (D245). A subagent's complete message yields one `TextDelta` or `Thinking` per block, each with
the `ParentCallId` of the call that spawned it (null on the session's own, which arrive as stream deltas, or whole from their message when no delta preceded it), and never a plan, a
usage tick or the session's fallback text. This door emits no child start or end event, by design (**D245**, **D253**); only a
protocol door registered with `childSessions:` yields `ChildSessionStarted` and `ChildSessionEnded` (**D346**). Here a child
**starts** at the `AgentTaskStarted` whose `Kind` is the agent's word `local_agent` (else at its first event with a parent), and
**ends** at the `AgentTaskEnded` of that task, else at the `ToolResult` of the call itself (a synchronous child opens no task). The
start states the lineage the frame did: `CallId` (the `ParentCallId` of the child's own events), `ParentTaskId`, `Depth`,
`SubagentType` and `Description`, each null where the frame states none; the end states `Status` and the same `CallId`.

**A task's output file** (`AgentTaskOutputFile`). Where a frame names the file a task's output goes to, the door yields its path once
per task, as a field of the frame: the Claude door's `output_file` (on the start if it carries one, else just before the task's end)
and a kept run's `outputFilePath` (on a spawn, progress or state frame). The Claude door also reads it, while a backgrounded command
runs, from that command's result: the sentence `Output is being written to: <path>.` in a result whose structured `tool_use_result`
names the task (`backgroundTaskId`), the one place the path is stated before the end (**D254**); a result without both yields no file.
The library reads no file: a host tails it.

**Which message said the words** (`TextDelta.MessageId`). Through the Claude door each `TextDelta` carries the `message.id` of the frame that
said it, so words can be grouped by message: a streamed delta has the id of the `message_start` before it, a whole message (a subagent's
too) its own. Null where the frame states none, and on every other door; it is never inferred.

**What the Claude door's init says it loaded, and the ends it reads** (**D252**). The `system/init` frame is also an `AgentLoaded` event
after that frame's `SessionStarted`: the `Tools`, `McpServers` (a name and the agent's own word for its state), `Skills` and `Plugins` the
agent lists, a missing list empty, and none at all when the frame carries none of the four. It is the agent's reading of itself, never the
host's request. An own assistant message whose words no stream delta carried yields them as one `TextDelta`, and a message whose words were
streamed yields none. A process that exits 0 after an assistant message with no `result` frame ends the turn `Ok` with subtype
`no-result-frame` and the last assistant text as `FinalText` (null if it had none): not a failure, unless an own tool call was never answered
(the turn stays `no-terminal-event`) or the message was an API error (it ends failed by that error). A non-zero exit is unchanged.

**Why a turn failed** (`SessionEnded.Failure`, set on every failed terminal of both CLI sessions, null on a good
one). `AgentFailure.Kind` is `Limit`, `Access`, `Transient` or `Fatal`, read from the door's OWN failure — a
rejected `rate_limit_event`, a result's `api_error_status`, a failed turn's message — and never from what the agent
said or a tool printed, so a model quoting "529 Overloaded" cannot stop its own turn. The kinds map onto the
existing verdicts and add none (`Limit` is `RateLimited`, `Access` is `AuthFailed`, `Transient` is `Failed`).
`Restriction` says what ran out (`Cause`), what it holds back (`Subject`) and how it ends (`Recovery`: a reset
moment, a retry-not-before, an owner action, or `Unknown`). Lyntai states a recovery only where the words or a
field do and never invents a deadline: a default cool-off is yours to choose. `Delivery` says whether the prompt
was read — `NeverSent` (nothing came back from the door), `Taken` (it answered) or `Uncertain` (a tool step had
begun) — which is what a retry has to know. A process fault is the harness's, not the door's: only its stderr may
name an `Access` failure, and the verdict of such a fault is still its stderr's read.

**What an agent can do** (`AgentProviderRegistry`). Both `Add*CliAgentSession` extensions also register an
`IAgentProvider` under the same `id`, and `AddLyntai` registers the `AgentProviderRegistry` that resolves one by id;
an unknown id throws `KeyNotFoundException` naming the ids that exist. `Describe()` returns an
`AgentProviderDescriptor`: its doors (`Id`, `Kind`) and, per door, one claim for EACH ability in `AgentAbilities.All`
(resume, read-only gate, MCP servers, disallowed tools, system prompt, model, steering, plan events, live usage, typed
failures, accounts, usage reading, permission requests, permission mode, effort, plugins, environment, and the six of a kept run: kept run,
queued words, keeping stop, model re-ask, replay told, repeatable open, and, after them, sign-in and child sessions). A claim is `Supported`, `Unsupported` or `Unknown`, with a `Source` (`Declared`, `Negotiated`,
`Measured`) and its `Evidence`; an ability nobody measured is `Unknown`, which a host reads as not promised, never
as not possible. Ask the descriptor rather than branching on an id. `Open(doorId)` returns the door's session, and
that session refuses an option its door states `Unsupported` before anything is spawned — one `SessionEnded` with
`ProviderVerdict.Unsupported`, subtype `option-unsupported` and `NeverSent` — where the keyed `IAgentSession` keeps
its own handling (codex's logs `DisallowedTools` and spawns). An `Unknown` ability is not refused: the option reaches
the door. Another agent is one `IAgentProvider` registered with `AddAgentProvider`; build it with `AgentProvider`
over a descriptor and a session per door and the refusal comes with it. Today's claims on the two CLI doors are
declared from the adapters, except codex's resume, which was measured; codex's plan events are `Unknown`.

**Running a turn under an account** (`AgentSessionOptions.Account`). An `AgentAccount` is a `Provider` (the id the
agent is registered under, `"claude-cli"` by default), a `Name` of your choosing and a `Home`: a configuration
directory you already set up and signed in. The door starts its child with the home in its agent's own variable, for
that turn only and over the same variable in the session's `environment`: `CLAUDE_CONFIG_DIR` for claude and
`CODEX_HOME` for codex (`Describe().Accounts.HomeVariable` names it). Lyntai creates no profile, signs in to none and
stores no credential (**D20**): it never opens the home, and the home is a path and no secret. Pass the home
absolute and existing, since the agent creates a missing one signed out and resolves a relative one against the
turn's working directory. A turn through `Open(doorId)` is refused, with no process spawned, when the account belongs
to another provider (subtype `account-other-provider`), when the door states `accounts` `Unsupported`
(`option-unsupported`), or when the name is blank, the home is blank or holds a control character, or an entry is
not one the provider reads (`account-invalid`, which the door's own session raises too); each is one `SessionEnded` with
`ProviderVerdict.Unsupported` and `NeverSent`. The keyed `IAgentSession` checks only the account's own shape, not whose
it is, so go through the provider when the account may be the wrong one.

**A permission mode, an effort and plugin folders** (`PermissionMode`, `Effort`, `PluginDirectories`, **D244**). Each is
the agent's own word, passed through and never interpreted, with an ability a door states. The claude door carries
`--permission-mode` for the words its `--help` lists (`acceptEdits`, `auto`, `bypassPermissions`, `manual`, `dontAsk`,
`plan`; 2.1.319) and `default`, which that version accepts without listing, `--effort` for `low`, `medium`, `high`, `xhigh` and `max`, and one `--plugin-dir` per fully qualified
folder (a repeat dropped, the contents never read); any other word, a relative folder, or a mode beside `SkipAllPermissions`
ends the turn before a spawn with `option-unsupported` and names what the door carries. **A named mode is your own gate:**
the turn's `ToolPolicy` mapping (`acceptEdits`) and its read-only write-tool denial are not applied beside it, while
`DisallowedTools` and the tools a headless turn always denies stand. **The codex door carries a mode and an effort** (**D341**): a mode is a sandbox word, `read-only`, `workspace-write` or `danger-full-access`, sent as `--sandbox` ahead of the tool policy's mapping (and refused beside a `CodexAgentOptions.SandboxMode` that names another), and an effort is `minimal`, `low`, `medium`, `high` or `xhigh`, sent as `-c model_reasoning_effort`; any other word, an approval word included (`exec` asks no one), ends the turn before a spawn. The levels are declared from the maker's reference and were not run here. The codex door states plugins and the HTTP door all three
`Unsupported` and refuse a turn that names one; the protocol door states a mode and an effort `Unknown`, `Negotiated` (a mode is
set through `session/set_mode` with an id the open's `modes` offers, an effort through the config option of category
`thought_level`, and an agent that refuses either, or offers none, ends the turn before the prompt) and plugins `Unsupported`; `AgentPick.Apply` sets `Effort` from the pool choice's.

**A conversation another client holds** (`AgentFailure.Conflict`, **D340**). When `codex-acp` refuses a resume with `data.reason` `thread_active_writer`, the turn ends before its prompt with `Conflict` `ConversationHeld` and `Delivery` `NeverSent`. The kind stays `Fatal`, so `AddAgentRetry` never resends over a live writer and the pool holds nothing; the host decides whether to wait, ask the person or start another conversation. The words of the refusal without that field state no conflict.

**An account's sign-in** (`IAgentAuthSource`, **D342**). A provider a CLI door registers is also an `IAgentAuthSource`, found by type test as `IAgentUsageSource` is, and its door states `sign-in`. `StatusAsync(account)` answers whether the account's home is signed in and as whom, with the program's own status command, and `LoginAsync(account, request, onOutput)` starts the program's sign-in under that home and calls `onOutput` with each line as it is printed, so a device code or an address reaches your UI while the call still waits; the state it left is read afterwards. A refused account (another provider's) or a failed program is a result, never a throw, and nothing is spawned for a refusal. The library reads no line (an address, a code or a port is the vendor's wording and where a browser runs is your deployment's) and offers no logout here. `ProviderLoginRequest.DeviceCode` asks for the program's device-code flow, for a machine with no browser: Codex runs `codex login --device-auth`, and Claude's login has no such flag and refuses it before a spawn (**D345**).

**Child agents** (`child-sessions`, **D343**, **D346**). By default every door states it `Unsupported`: a child's work shows among the session's own events with `ParentCallId` set to the call that spawned it, on the Claude CLI door and the protocol door alike, and the spawning call stays in the parent's stream. Rely on that stamp for lineage. A host that keeps a surface per child registers the protocol door with `childSessions: AcpChildSessions.ClaudeAgentAcp`: a child then arrives as `ChildSessionStarted`, its own events as `ChildSessionUpdate`s carrying its id (never the session's answer) and its end as `ChildSessionEnded`, and **the spawning call leaves the session's stream**, so a transcript that reads that call loses it.

**A turn's own variables** (`AgentSessionOptions.Environment`, **D244**). A turn can hand its child variables of its own, a null
removing one it would inherit. They sit over the registration's `environment` and beneath the account's, so a pool's account home
and keys still win, and the codex door sets its MCP bearer variables above them. The same rules as an account's `Environment` hold
for a value: it is a secret that goes into the child's environment and nowhere else, and `AgentSessionOptions.ToString()` lists the
names only. A name no environment can carry, or a value with a control character, ends the turn before a spawn
(`environment-invalid`); the HTTP door has no process and states `environment` `Unsupported`.

**An account that is a key** (AG17). `Home` may be left out, and `Environment` carries variables for that turn's child
only: an API key, a gateway's base address. Each name must be one the provider declares it reads
(`Describe().Accounts.Variables`, the home variable first; claude: `ANTHROPIC_API_KEY`, `ANTHROPIC_AUTH_TOKEN`,
`CLAUDE_CODE_OAUTH_TOKEN`, `ANTHROPIC_BASE_URL`; codex: `OPENAI_API_KEY`, `CODEX_API_KEY`; declared from the programs'
documentation, not measured), matched exactly, and the home variable is set by `Home` and never as an entry; anything else
is `account-invalid` before a spawn. An empty value is set empty, which blanks a variable the child would otherwise
read, as a gateway that takes its key in one variable asks. A value goes into the child's environment and nowhere else
(the shape of `AgentMcpServer.AuthToken`): not argv, a log line, a diagnostic or an event; `AgentAccount.ToString()`
lists the entries' names and no value; and the pool files an account by `Provider` and `Name`, so nothing is
persisted. The same account listed in two choices must carry the same entries. The value is yours to hold; a pick hands
back the account you listed, so read it from your own store when you build the pool. An ACP door states its own
list: `AddAcpAgentSession(..., accountHomeVariable: "...", accountVariables: [...])`; none declared refuses any entry.
A usage read (`AddAgentUsageReading`) of a key account is `account-refused`, since a key has no signed-in allowance.

To keep an agent from inheriting another provider's credentials, strip the names that provider declares: set each
`Variables` entry of the others to `null` in the session's `environment` (a null value removes a variable from the child).
Which to strip is your deployment's policy, and the list is the provider's fact.

**One account across an agent's doors** (`agent:`, **D234**). A CLI and an ACP adapter of one vendor are two
providers with two ids, so by default an account built for one is refused by the other. Pass the same `agent:` string
to each registration (`AddClaudeCliAgentSession(agent: "claude")`, `AddAcpAgentSession("claude-acp", …,
accountHomeVariable: "CLAUDE_CONFIG_DIR", agent: "claude")`; the string is yours and no vendor name is special) and
file the account under it (`AgentAccount.Provider = "claude"`): each door accepts it, the account's home reaches the
child in that door's variable, and an account filed under a door's own id still reaches that door alone. List the one
account in the choices of each provider and the pool holds it once: a limit, a cool-off, a clear or a probe lease on it
through one door is the other's too, as is a model held on it; an endpoint restriction stays the one provider's.
Every door of an agent must read the home through the same variable: a door that does not is refused when it is
registered, and a door that names an agent but reads no account is refused too. A host's own provider states
`AgentProviderDescriptor.Agent` and registers through `AddAgentProvider(descriptor, factory)` to be held to the same rule
at the call. A pool built over an account whose key is neither its choice's provider nor that provider's agent throws
when it is built. Holds already stored for an account filed under a provider id stay where they were; an account moved
under an agent starts without them.

**An agent that speaks the Agent Client Protocol** (`AddAcpAgentSession`). Any ACP agent (`claude-agent-acp`,
`codex-acp`, your own) is a third door: JSON-RPC 2.0 over the stdio of a process started for the turn and ended with
it. It registers keyed by `id` and as an `IAgentProvider` with one door, `"acp"`, and adds no unkeyed
`IAgentSession`, so the CLI door you resolve unkeyed does not change. It is its own provider, with its own id:
`"claude-acp"` is not `"claude-cli"`, and an `AgentAccount` names the one it belongs to, or the agent both name.

<!-- compile-given: string cwd; -->
```csharp
services.AddLyntai(b => b
    .AddAcpAgentSession("codex-acp", "codex-acp", accountHomeVariable: "CODEX_HOME"));

var door = sp.GetRequiredService<AgentProviderRegistry>().Get("codex-acp").Open("acp");
var result = await door.RunAsync(new AgentSessionOptions { Prompt = "Summarise the repository.", WorkingDirectory = cwd });
Console.WriteLine($"{result.Verdict}: {result.FinalText}");
```

**An agent with extensions of its own** is taught to the door by an `IAcpExtensionReader` passed as `extensions:`, which
reads an update's `_meta`, an error's `data` and a prompt answer's `_meta` and answers events or an `AgentFailure`. Naming
a set replaces the default, which is every shipped reader (`AcpExtensionReaders.Default`), so a door for one agent narrows
to that agent's keys and a third agent's reader is named beside them.

<!-- compile-given: IAcpExtensionReader myAgentReader; -->
```csharp
services.AddLyntai(b => b
    .AddAcpAgentSession("my-acp", "my-agent-acp",
        extensions: [AcpExtensionReaders.AirSessionFailure, myAgentReader]));
```

**A person who decides a tool call** is handed the agent's `session/request_permission` by an `IAcpPermissionApprover`
passed as `permissionApprover:`, and the door then states `permission-requests` `Supported` (`Unsupported` where none is
registered, when the tool policy answers). It is asked for each request of a write turn, with the agent's tool call
(its own JSON) and the options it offered, and answers `Approve` (the `allow_once` option, never an `allow_always`),
`Deny` (`reject_once`, else `reject_always`, else the protocol's `cancelled`) or `Choose(optionId)` for one of the agent's
own, an `allow_always` included. The agent is answered once: when the approver answers, when the turn is cancelled
(`cancelled`), or when half of the turn's inactivity window has passed with no answer, which is a refusal and leaves
the agent the other half to act on it before the clock ends a silent process. An approver that throws, answers null or
names an option the agent did not offer refuses; a read-only turn rejects without asking, so the gate stays a promise.

<!-- compile-given: IAcpPermissionApprover askThePerson; -->
```csharp
services.AddLyntai(b => b
    .AddAcpAgentSession("claude-acp", "claude-agent-acp", permissionApprover: askThePerson));
```

**A person who takes longer than that** is waited for when the host registers it: `permissionWait:
AcpPermissionWait.AsLongAsApproverHolds` makes a request wait as long as the approver holds it, with no refusal at half the
window, and tells the process runner not to read the wait as a silent agent (`InactivityPause`): the runner's window is
stopped while any request is held and starts again from the answer. The turn is still ended by its caller's cancellation,
which answers the request `cancelled`. It needs an approver and a runner that says it can be told
(`IProcessRunner.CanPauseInactivity`; the shipped `ProcessRunner` can), and a session whose runner cannot be told is
refused when it is first built from the container. The default stays half the window, so an approver registered and forgotten
never hangs a turn.

<!-- compile-given: IAcpPermissionApprover askThePerson; -->
```csharp
services.AddLyntai(b => b
    .AddAcpAgentSession("claude-acp", "claude-agent-acp",
        permissionApprover: askThePerson, permissionWait: AcpPermissionWait.AsLongAsApproverHolds));
```

**A run kept across turns** is an optional second door onto the same agent: register it with `keptRun: AcpKeptRun.ClaudeAgentAcp`
(`claude-agent-acp`, the one agent whose record shows it; any other agent states the abilities `Unknown`) and the provider is also an
`IAgentRunProvider`, found by type test on what the registry returns. `OpenRunAsync` spawns the agent once and opens its session
once; each `SendAsync` is a turn of it, the one-turn stream with exactly one `SessionEnded`, the open's `AgentOffers` and
`SessionStarted` leading the first. `AgentSessionOptions.Prompt` is read as nothing there, `SystemPrompt` leads the first prompt only,
and an `Account` is the run's for its life. **A word** is a `SendAsync` on a busy run, taken where the door states `queued-words`
`Supported`: the agent queues it and folds it into the running turn at its next step, so the earlier turn ends `Ok` with subtype
`folded` and every usage count 0, and the later turn owns the rest; the run never sends `session/cancel` with a word on its way
(`StopAsync` then sends nothing and returns false: stop again once the earlier turn has ended). **A refusal is a turn, never a
throw**: `SendAsync` is refused with an `Unsupported` `SessionEnded` (`NeverSent`) of subtype `run-busy` where the door takes no
word, and `run-request-held` while a permission request is held, since no record shows a word beside one. A run whose open failed, or that was refused
before a spawn (an option the door cannot honour, a blank resume token, a runner that cannot pause its window), is already over: its
`Ended` holds the typed failure, and the host opens another run, since the library never repeats an open. `StopAsync` sends
`session/cancel` as the one-turn door does and the turn ends as a cancelled one does; whether a turn after a stop is usable is the
`keeping-stop` ability, `Unknown`. `DisposeAsync` closes stdin and ends the process. The process's inactivity window counts only while
a sent turn runs, so the runner must be able to pause it (`IProcessRunner.CanPauseInactivity`; the shipped one can).

**Background work and the turn it wakes**: a run declares AIR's `asyncTasks` at `initialize`, so the frames for work the agent
backgrounds are `AgentTaskStarted` and `AgentTaskEnded` events (a task the agent stopped and then saw complete is reported ended
twice, and the last is its ending; an `AgentTaskOutputFile` names the file its output goes to). An agent whose background work ended may speak again with no prompt out: that is a woken
turn, an `AgentRunTurn` on `run.WokenTurns`, whose events lead with the task endings that were seen while nothing ran. It ends
only when you say so, by `AgentRunOptions.WokenTurnQuiet` passed to `OpenRunAsync` (silence, while it has no call open and no
request held, ends it with subtype `quiet`); with none set the library never ends one, and `SendAsync` is refused, `run-woken-turn`,
while one runs, since a prompt sent into it is never answered.

**A steer** cuts into the running turn at once, where a word waits for the agent's next step: the run is an `IAgentRunSteering`,
found by type test, and the door states `steering` `Supported` (**D347**). `SteerAsync(words)` answers where the words went:
`Injected` (the step in flight is cut, the turn goes on to its one end, and a call it had announced may never be finished),
`PromptRequired` (no turn ran, and the door asks the agent to leave the words to you: send them with `SendAsync`) or
`StartedNewTurn` (an agent that began a turn with them anyway: it is a woken turn on `WokenTurns`). It is refused, as a result and
never a throw, where the agent's open did not state `_meta.steering.supported` (`run-steering-unavailable`), while a request is held,
while a woken turn runs or a stop is out, and a stop is not sent while a steer waits for its answer. `Failed` means the landing is
not known: an error, an outcome the door has no reading for, or the run's end first.

<!-- compile-given: IAgentRunProvider runs; -->
```csharp
await using var run = await runs.OpenRunAsync("acp", new AgentSessionOptions { Prompt = "", WorkingDirectory = "/work" });
var turn = await run.SendAsync("read the failing test");
await foreach (var evt in turn.Events)
{
    if (evt is TextDelta words) Console.Write(words.Text);
}

var next = await run.SendAsync("now fix it");   // the same process and conversation
```

**The `claude` CLI door keeps a run too**: `AddClaudeCliAgentSession`'s provider is also an `IAgentRunProvider`, opening one
`-p --input-format stream-json` process with stdin held open, a user line per turn, each turn ended by its own `result`. The open is
the spawn, so `SessionId` is null until the CLI's first `system/init`, which comes with the first turn; `SystemPrompt` rides the
launch and holds for every turn, and the `McpServers` document lives as long as the run. `StopAsync` writes the CLI's interrupt
request: the turn ends failed, subtype `cancelled`, a line is refused `run-busy` until that turn has ended and the interrupt is
answered, and an interrupt unanswered for 5 s ends the run. A word on a busy run is refused `run-busy` (`queued-words` `Unknown`: on
that wire a word folds into a tool step but becomes the next turn after a streaming one, and nothing tells which). There is no steer
and no woken turn: `WokenTurns` completes empty, and while the CLI speaks with no turn of yours running a line is refused
`run-woken-turn` until its `result`, read as unread frames on your next turn.

A turn is `initialize`, then `session/new`, or for a `ResumeToken` `session/resume` where the agent's `initialize`
answer states `sessionCapabilities.resume` and `session/load` where it states `loadSession`, then `session/prompt`.
An agent that states neither refuses the turn before the prompt (`option-unsupported`, `NeverSent`), which is why
the door states `resume` as `Unknown` with the source `Negotiated`: only the agent can say. A load's replay of the
conversation is dropped. **A `Model`** is set between the two: the door reads the agent's model option from the
`session/new` answer by its `category` (never its id: `claude-agent-acp` calls it `model`, `codex-acp` another word),
sends `session/set_config_option` and prompts only when the agent took it. An agent that states no model option, one that
answers the set with an error, and one that answers another model from its own list end the turn the same way as an
unsupported `resume` (`option-unsupported`, `NeverSent`, no `SessionStarted`), with the agent's words and the models it
offers in the diagnostic; an id the list does not name is the agent's to accept, so the list does not judge it. The
door states `model` as `Unknown`, `Negotiated` for the same reason. The mapping is the protocol's own words and nothing inferred: `agent_message_chunk` is
`TextDelta`, `agent_thought_chunk` `Thinking`, `plan` `PlanUpdated`, `tool_call` a `ToolCall` and a finished
`tool_call_update` a `ToolResult` (the name is the protocol's `kind`, the payload the update's own object, so read
`title` and `rawInput` from it), and the prompt's `usage` is a `UsageFinal` and a `UsageReading`. A count the agent
does not send is `null` on the reading; counts are the agent's own (`codex-acp`'s input excludes what it read from a
cache). The open's answer is an `AgentOffers` event before any set or the prompt (the config options with category, id, current value and values, the modes, each list cut to 25), yielded on a refused turn too and never counted toward delivery. `usage_update` carries the context window, not counts, so no `UsageLive` is emitted: it is a `ContextReading` (`UsedTokens`,
`WindowTokens`), each figure null when the agent did not send it.

A failure is read from the agent's own fields, never its prose: the JSON-RPC error's code (`-32000` is access) and
`data` — `errorKind` from `claude-agent-acp` (the same categories the claude door reads), `codexErrorInfo` with the
sentence in `data.message` from `codex-acp` — a rejected rate-limit frame `claude-agent-acp` forwards, and the
`sessionFailure` field the door declares at `initialize`, which is how `codex-acp` says a failure it ends with
`end_turn`. A sentence only fills a detail the fields left open, such as when a limit resets. A stop reason of
`refusal`, `max_tokens`, `max_turn_requests` or `cancelled` unrequested is a fatal failure. An agent that fails a turn
with `end_turn` and no field reads as a clean end, because nothing on its wire says otherwise.

`session/request_permission` follows `ToolPolicy`: read-only rejects every request, write allows each once and never
for good, and an agent in a mode that asks for nothing is gated by its mode. A write turn's requests go to a person
instead where the registration passes a `permissionApprover:` (above); a read-only turn never asks it. The door
offers no filesystem and no
terminal, and answers any other request `method not found`. `DisallowedTools` is `Unsupported`, and so is steering
unless the registration keeps a run (`keptRun:`, above);
`SystemPrompt` is a leading text block; plan events are `Unknown` until a real agent's plan is recorded. Cancelling
the token sends `session/cancel` and waits for the agent's answer for `AcpAgentSession.DefaultCancelGrace` (5 s)
before killing the process, and the cancellation then propagates. `accountHomeVariable` is `CLAUDE_CONFIG_DIR` for
`claude-agent-acp` and `CODEX_HOME` for `codex-acp`, which exits at startup when its home does not exist; left null
the door states `accounts` `Unsupported`. A BYO `IProcessRunner` must implement `ExchangeLinesAsync`, the live-stdin
member the shipped runner has, or the turn is refused (`runner-unsupported`) before it spawns. The tests run against a stand-in
(`devtools/scripts/acp-stub.mjs`) at zero tokens; set `LYNTAI_LIVE_ACP=1` with an agent installed to run the two live
tests, which use an empty home with every credential variable removed and so cannot sign in or spend a token.

**A chat-completions endpoint as an agent** (`AddHttpAgentSession`, **D233**). A model reached over HTTP is one more
provider when Lyntai's own `ToolLoop` is its executor: the registered tools, guards, selector and `IToolApprover`s run
the turn, and the door is `"http"` (kind `AgentDoorKinds.Http`), keyed by `id` and an `IAgentProvider`, with no unkeyed
session. It speaks the OpenAI-shaped wire at the URL it is given (an Ollama server at its `/v1`) and has **one pinned
route**: nothing falls over to another endpoint, so a retry is `AddAgentRetry`'s alone.

<!-- compile-given: string key; -->
```csharp
services.AddLyntai(b => b
    .AddHttpAgentSession("openrouter-agent", o =>
    {
        o.BaseUrl = "https://openrouter.ai/api/v1";
        o.ApiKey = key;
        o.Model = "vendor/model";
    }));

var door = sp.GetRequiredService<AgentProviderRegistry>().Get("openrouter-agent").Open("http");
var result = await door.RunAsync(new AgentSessionOptions { Prompt = "Summarise the open tasks.", ToolPolicy = AgentToolPolicy.Write });
Console.WriteLine($"{result.Verdict}: {result.FinalText}");
```

A turn's events are the loop's, at turn granularity: assistant text, a `ToolCall` and a `ToolResult` per round trip, a
`UsageFinal` and one `SessionEnded`, with no `SessionStarted` since the loop has no session id. **A read-only turn is
offered no tool**; a write turn is offered the registered ones less `DisallowedTools`. The door states `resume`,
`mcp-servers`, `steering`, `plan-events`, `live-usage`, `accounts` and `usage-reading` `Unsupported` (the key is the
registration's own), `model` `Unknown` (the id is the request's `model` field, and whether the endpoint runs it is the
endpoint's: a single-model `llama-server` answers with the one it loaded), and every option it cannot honour is refused
before any call. **The turn's prompt, system prompt and each tool's result go to the endpoint, which may be a remote
service**; which repositories that may include is yours to admit. A failed turn's `Failure` is read from the response's
own status, `Retry-After` and error envelope (`ProviderVerdictClassifier.ReadHttpFailure`), a transport fault being
`Transient`. Each request goes out once: an empty or malformed body is the turn's failure, where `AddHttpProvider`'s
provider sends the request once more, so the retry below is the only one the door has. `Delivery` is `NeverSent` only when the connection never opened, `Taken` once any response arrived,
`Uncertain` once a tool ran and for a request that may have left without an answer. Cancelling the token propagates
as on the other doors, never as a failure. Like every session it is not bound by the front door: no cap, limiter,
cache or refusal screen applies.

**Retrying a transient failure** (`AddAgentRetry`, off unless you call it). Every registered `IAgentSession` —
unkeyed and keyed, whichever order you register them in — is wrapped in a `RetryingAgentSession` when `AddLyntai`
finishes composing. It acts on `Failure.Kind == Transient` and nothing else, at most `MaxRetries` times (default
2), waiting `InitialDelay` doubled per retry up to `MaxDelay` — or a stated retry-not-before moment, if that is
later and within `MaxDelay`. The wait runs on the container's `TimeProvider` and a cancellation cuts it. What it
sends depends on `Delivery`: `NeverSent` sends the same prompt again; `Taken` resumes the conversation from the
failed attempt's session id with `ContinueWord` (default `"continue"`), marked `AgentSessionOptions.ContinuesTurn` so the
Codex exec and protocol doors do not send again the system prompt the conversation holds (the Claude door's
`--append-system-prompt` lasts one process, so it still carries it), and with no session to resume does not
retry, since resending would send the prompt twice; `Uncertain` is never retried, as a tool step may have acted. Wrapping keeps
who disposes a session: one registered by factory or type is disposed with the provider or scope that built it, and an instance
stays yours.
Events are forwarded live, so a retried turn's stream holds the failed attempt's events and then the next
attempt's, and only a failed terminal that is about to be retried is withheld: you see one `SessionEnded`, the
last attempt's, and a transient failure that was not retried says why in its `Diagnostic`. One layer owns the
budget: wrapping a `RetryingAgentSession` in another, or registering one by hand beside `AddAgentRetry`, throws.

**Carrying a conversation to another agent** (a transcript and a brief; no model, no memory engine). Wrap a
session in `new RecordingAgentSession(session, recorder, new AgentConversationSource(providerId, doorId, account))`
— or call `recorder.BeginTurn(source, options)` and `recorder.Add(event)` yourself — and `recorder.Transcript`
holds each turn: your prompt and system prompt verbatim, the agent's last message (the terminal's `FinalText`, else
the text after its last tool step), a count per tool, its last plan, the session id and the end. Thinking and
diagnostics are not kept, and where the transcript is stored is yours. A recorder is one conversation, one turn at
a time, so build it per conversation rather than registering one.

`AgentBriefComposer` (registered by `AddLyntai`; `AddAgentBrief(o => o.MaxCharacters = …)` sets the bound,
default 6000) turns a transcript and your own facts into the text a fresh agent is handed: a preamble saying it is a
record and not the agent's memory, **your words verbatim and first** (the request as first written, later prompts,
standing instructions), your facts, a block per turn, the last plan, and a count of what was left out. Everything an
agent said is a claim: its lines are quoted behind `> `, so it cannot pose as yours or open a section. The bound is
in Unicode characters and **cuts in a fixed order, first to go first**: tool lines (oldest turn first), agent
messages (oldest first, the newest turn's kept longest), the plan, the newest message, then your facts
(last-listed first). Your words, the turn headers and the count are never cut; a brief they alone outgrow is
returned with `WithinBound` false, and so is one no cut shortens, since the count is itself text.

`AgentHandover.Decide(transcript, targetDescriptor, doorId, account)` says what to do next: **resume** with the
recorded session id when it is the same provider, door and account and the door states `resume` `Supported`
(`Unknown` is not promised); otherwise a **fresh session handed the brief**, with the reason (`ProviderChanged`,
`DoorChanged`, `AccountChanged`, `ResumeUnsupported`, `ResumeNotMeasured`, `NoSuchDoor`, `NoConversation`).
`decision.Apply(nextOptions, brief)` returns the options to run: the token set, or the token cleared and the
prompt led by the brief with your new request after a marker. When to hand over stays yours.

**Running turns across several accounts** (an account pool; `AddAgentAccountPool`, off unless you call it). List your
`AgentChoice`s in the order you prefer them — a provider, optionally a model and an effort word, and the accounts to
try for it — and the pool answers which account the next turn runs on, walking a choice's accounts before the next
choice. **Ask once per turn**, run the turn on the pick, and give the pick back with the turn's terminal event; a
rotation therefore lands on the next pick, never inside a turn:

<!-- compile-given: AgentAccountPool pool; IAgentSession session; AgentSessionOptions turn; -->
```csharp
var asked = await pool.PickAsync();
if (asked.Pick is { } pick)
{
    SessionEnded? ended = null;
    await foreach (var e in session.StreamAsync(pick.Apply(turn)))
        if (e is SessionEnded end) ended = end;

    await pool.ReportAsync(pick, ended!);          // a failure's restriction is held; a success clears the attempt's
}
else
{
    // every seat is restricted: asked.ReadyAt is the earliest moment time alone could free one (null = only you can)
}
```

`pick.Apply(options)` sets the options' `Account` and, when the choice names them, the `Model` and the `Effort` (the
host's own stand otherwise); a door that does not carry the effort refuses the turn. The pool never sleeps and never
decides to wait.

**What a failure holds.** The door's own `Restriction` (never the agent's words) is held on what it covers, and a seat
runs only if EVERY restriction covering it permits: `Account` holds the account, `Endpoint` the provider (all its
accounts), `Model` and an unstated subject the account and model that met it. `Pool` holds the allowance an
`IAgentAllowanceSource` showed several accounts share — a door implements it beside `IAgentProvider` and gives its
evidence — and with none, only the account it was seen on, because another profile name proves nothing. A limit or an
access failure holds something even when the door stated nothing more; a transient or fatal failure only when it
carries a restriction. Two limits on one account are two holds, with their own moments.

**A hold ends, and then proves nothing.** A stated reset or retry-not-before moment passing releases the hold; so does
`ClearAsync(id, revision)`. A released hold permits ONE attempt at a time, leased for `AttemptLease` (default 30
minutes, which should outlast your longest turn) — a second ask is turned to the next seat. That attempt's success
removes the hold; its failure restates it at the next revision, so a clear you made from an older reading cannot lift
it (`ClearAsync` returns false). An **owner action** (an empty balance, a signed-out account) never expires: only your
clear releases it. A recovery the door did not state holds until you clear it, because Lyntai invents no deadline;
set `UnknownProbeAfter` to let a probe through after a cool-off of your choosing — a bare 429 reads this way, and
without it holds its seat until you act. `HoldsAsync()` lists every hold with its id, revision, state and the moment
time alone releases it.

`ReportReadingAsync(account, measuredAt, hasRoom)` takes a reading of an account's allowance, the input an
`IAgentUsageSource` read can feed (below), though nothing connects the two for you. It lifts a hold with a stated reset moment only when the reading shows room and was measured after
the hold was taken; an older reading, one that shows nothing (`null`: absent is unknown, never zero), an owner
action, an unknown recovery and a service's own retry-not-before (a `Retry-After`) are left alone. Which permitted seat serves beyond the first is an `IAgentAccountPolicy`
you register yourself; only the ordered walk ships.

Holds are written through the registered `IKeyValueStore`, one key per hold under `lyntai:agent-pool:<name>:hold:`
(`AgentPoolOptions.Name`), and read back on first use, so a restart keeps them and an attempt that was in flight when
the process died bars the seat until its lease runs out; with no store the pool is process-only. **Two processes
sharing one pool are not supported**: the store has no compare-and-set, so each would hold its own picture and the
last writer would win. Give each process its own pool name, or one owner.

**Reading an account's whole allowance** (`IAgentUsageSource`; `AddAgentUsageReading`, off unless you call it). A turn
reports its own usage; what an account has left across every surface is only the vendor's own server's to say, so
this asks it. Find it by type test on the provider and call it yourself — **nothing in the library ever does**, not a
turn, a retry, a pick or `ReportReadingAsync`, because each read starts the vendor's binary under the account's home:

<!-- compile-given: AgentAccount account; AgentAccountPool pool; -->
```csharp
// services.AddLyntai(b => b.AddClaudeCliAgentSession().AddAgentUsageReading(o => o.Timeout = TimeSpan.FromSeconds(45)));
if (sp.GetRequiredService<AgentProviderRegistry>().Get("claude-cli") is IAgentUsageSource usage)
{
    var reading = await usage.ReadAllowanceAsync(account);
    if (reading.IsKnown)
        foreach (var w in reading.Windows) Console.WriteLine($"{w.Name}: {w.UsedPercent}% used, resets {w.ResetsAt}");
    else Console.WriteLine($"unknown: {reading.UnknownReason}");

    await pool.ReportReadingAsync(account, reading.MeasuredAt, reading.HasRoom);   // yours to wire; the pool never asks
}
```

Without `AddAgentUsageReading` (or with `o.Enabled = false`) a read answers `disabled` and starts nothing. When on, a
read asks the binary its version first (of no account's home) and **starts the server only for a version whose
signed-in usage response is validated** — claude 2.1.296 and codex-cli 0.160.0, which the descriptor's
`usage-reading` claim names in `AppliesTo`; any other version reads `version-not-validated`, and one whose
version cannot be read reads `version-unreadable`. The server is claude's `-p --input-format stream-json` with a `get_usage` control request, or
codex's `app-server` with `account/rateLimits/read`; neither spends model usage. Each request is written only once the
answer to the one before it has arrived, and an error answer to the first ends the read as unknown. It runs under the account's home,
in a fresh empty working directory (so no project's extensions load), bounded by `AgentUsageReadingOptions.Timeout`
(default 30 seconds); the process tree is ended when the answer arrives, the time passes, the server ends, or the
token is cancelled, which rethrows. It needs a runner that can hold a process open (`IProcessRunner.ExchangeLinesAsync`, the live-stdin member;
the shipped one does, a runner of your own that does not reads `runner-unsupported`).

**A version you chose.** A host that keeps an agent at a version of its own sets `AgentUsageReadingOptions.VersionPolicy`:
`AgentUsageVersionPolicies.AnyVersion` starts the server on whatever is installed with no version probe, and an
`IAgentUsageVersionPolicy` of yours says whether the binary is probed (`ProbesVersion`) and whether the server starts
(`ShouldStart`), given the provider, the account, the version read and whether the library validated it. The default is
`ValidatedOnly`. **The claim does not move**: the descriptor names the same validated versions under every policy, and an
answer this reader does not recognise is `unrecognised-answer` whichever policy let the server start, so a wider policy
risks only a read that is unknown. The reading names the `Version` it was read on and `VersionValidated`, so a reading taken
under your policy is told from a validated one (`VersionValidated` false); under `AnyVersion` both are null. A policy that
throws reads `version-not-validated`, and a version that cannot be read reads `version-unreadable` without asking it.

**Where the server runs, and what it is told.** **The folder is a project to the vendor**: it keys state by that path and
loads the project's extensions from it. `AgentUsageReadingOptions.WorkingDirectory` is a function of the account that
returns a fully qualified path, or null for the fresh folder above (removed when the read ends). A named folder is
created when absent and **never removed or emptied** — it is yours, so name one only where the vendor keeping state
there, or loading what it holds, is meant. A path that is not fully qualified, holds a control character, or comes from a
function that throws reads `account-refused` before anything starts, the version probe included. `ClientName` and
`ClientVersion` (default `lyntai` and `1`; 1 to 64 characters, no control character, refused where
`AddAgentUsageReading` sets them) are what codex's `initialize` tells the server its client is, since a server may act on
it; claude's control request carries no client, so both are ignored there.

**What a start may do is declared, not hidden.** The `usage-reading` claim's `SideEffects` lists `RefreshesCredentials`,
`ChangesConfiguration`, `LoadsExtensions`, `OpensListener` and `LeavesProcess` as things the vendor's start MAY do,
since none can be ruled out from outside. Seen on a start under an empty home: claude wrote `.claude.json`, `backups`,
`plugins` and `sessions` into it; codex created its state databases and a skills folder and made a network request.
Whether a read disturbs a turn running on the same home was not measured, so read an account between its turns.

**The reading** (`AgentAllowanceReading`) holds the windows the server stated (`AgentAllowanceWindow`: `five-hour`,
`weekly`, or `<n>-minutes` for another length, each with `UsedPercent`, `Length` and `ResetsAt` where stated), the
`Plan` the server named and `MeasuredAt`, on the library's clock. `UsedPercent` is kept as the server wrote it
(`23.5` is 23.5), with a `UsedStep` of the least difference its digits show (1 for `23`, 0.1 for `23.5`, null in exponent
form); a window stating a use or a reset is kept with the other null, and one stating neither is left out. A window with a
`Scope` is not the account's own limit — Claude's `seven_day_<scope>` weeks, a Codex limit other than the own one from
`rateLimitsByLimitId` — and `Limits` holds Claude's `limits[]` rows by kind and scope, `LimitId` Codex's name for the own
limit. The reading does not carry the account id, the credits or any severity. **Anything else is unknown with a reason** from
`AgentAllowanceUnknown` — a failure to start, a timeout, a server that ended, a signed-out account (`not-signed-in`,
`allowance-not-reported`), or an answer that does not match what the validated version sends (`unrecognised-answer`,
which a stated value this reader cannot recognise also reads) — and is never a guess or a zero. The library keeps no
account id and no token. `reading.HasRoom` is false when one of the account's own windows (`Scope` null) is full, true when
every one shows room, and null otherwise: it is exactly the pool's `hasRoom`, and wiring the two is yours. A full scoped
week is not an account with no room; read `Windows` for a scope's own. **Not established:** the shape of a scoped row and
of a second Codex limit on a signed-in account — their captures are derived from the source, not recorded.
