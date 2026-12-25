# lyntai

Long-term memory for an application, kept in a SQLite file: what was said, what was decided, what was learned. It is found
again by its words, by its meaning and by what it is tied to. A fact that changed gives way to the new one and stays readable
as history.

A library, not a service: no server, no window, no dependencies. It uses the SQLite inside Node, so it needs Node 24 or later,
or the main process of an Electron that has it (45 does).

```sh
npm install lyntai
```

```js
import { openMemory } from 'lyntai'

const memory = openMemory('memory.db')
const here = { taskKey: 'home', scope: 'people' }

const paris = await memory.remember({ ...here, content: 'Mei lives in Paris.', metadata: { source: 'letter, 5 January' } })
await memory.remember({ ...here, content: 'She asked us to water the plants.' })

// by its words
const { items } = await memory.recall({ taskKey: 'home', query: 'where does Mei live' })

// by what was written around it, though it shares no word
const around = await memory.expand(paris.id, { lens: 'wander' })

// corrected: the new fact answers, the old one is history
await memory.remember({ ...here, content: 'Mei lives in Berlin.', supersedes: [paris.id] })
await memory.recall({ taskKey: 'home', query: 'Mei lives' })                        // Berlin
await memory.recall({ taskKey: 'home', query: 'Mei lives', validity: 'history' })   // both, Paris with its end and its successor

memory.close()
```

## Models

It calls no model of its own. Pass functions that do:

```js
const memory = openMemory('memory.db', {
  embedder: { model: 'bge-m3', embed: async (texts, role) => /* a vector for each text */ },
  ask: async ({ system, user }) => /* what your language model answers */,
})
```

Without `embedder` nothing is found by meaning, only by words ("car" does not find "automobile"), and entries that resemble one
another are not tied. Without `ask` nobody says what an entry is about, so two entries about one person under two names stay
apart. All else works the same, and does when a model fails: `onModelError` is told, and `reindex` later embeds what was missed,
or everything after `model` changed.

A write is in the file before a model is asked, so a model cannot lose it. `remember` resolves when the models have answered:
give them a time limit of your own, or do not wait for it.

## What there is

| | |
|---|---|
| `remember` | stores an entry; `supersedes` replaces others, `links` says what it has to do with others |
| `findUpdates` | the entries a new one may be a correction of, for you to confirm |
| `recall` | finds, best first, as headlines, matching passages or whole |
| `expand` | opens one entry, with what it is tied to |
| `walk` | goes on from a recall, tie after tie, for as long as you read |
| `link` | ties two entries afterwards |
| `end` | ends an entry nothing replaces, with the reason |
| `forget` | deletes a scope or a task; once the file is closed, its words are nowhere in it |
| `prune` | deletes what has surely faded, or was last written before a date |
| `count`, `reindex`, `close` | |

## How it behaves

- **A task is a wall.** Nothing is read, tied or corrected across two `taskKey`s. A `scope` only divides a task: in a recall it
  says where to look, and a tie may still bring an entry of another scope. With `lens: 'lookup'` nothing does.
- **Memory fades by what comes after it, not by the calendar.** What is used is fresh again, and what is found together is tied
  together. Fading only lowers an entry's rank: nothing is deleted by it.
- **`grade: 'authoritative'`** is for what would be wrong to forget. It never fades and comes back whole. Such entries have
  places kept on a page, up to half of it when that much else was found.
- **`lens: 'lookup'`** finds and changes nothing; **`lens: 'wander'`** finds, then follows every tie, the order of writing
  included. With `threadKey`, the metadata key that names a conversation, it follows one as far as its messages still hold, and
  from end to end with `validity: 'history'`.
- **The same words in one scope are one entry, as long as they speak of the time it held.** Writing them again refreshes it: what
  the write states replaces, what it leaves out stays. Once it has ended they are a new entry, so a fact can come back and what
  held before stays as it was. An `occurrence`, such as a message's id, always makes them an entry of their own.
- **Valid time is what the writer says.** `validFrom` and `validTo` say when a fact held, and `validity` reads what holds now, on
  a date, or everything. Nothing is guessed from the text.
- **It runs on the thread that calls it.** With an embedder a recall compares every vector of the task, about a tenth of a second
  for ten thousand entries.

## The file

Several processes can share it. A write waits up to five seconds for another's and then fails; a recall is returned all the same.

Everything is in the one SQLite file. To back it up or move it, `close()` and copy it; while it is open the newest writes are in
the `-wal` file beside it and a copy would lack them, so use `backup` of `node:sqlite` instead.

## License

MIT
