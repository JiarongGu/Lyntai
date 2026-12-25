# lyntai

Long-term memory for an application, kept in a SQLite file: what was said, what was decided, what was learned. It is found
again by its words and by what it is tied to. A fact that changed gives way to the new one and stays readable as history.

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

## How it behaves

- **A task is a wall.** Nothing is read, tied or corrected across two `taskKey`s. A `scope` divides a task and can be left out
  of a recall.
- **A recall is an index.** It returns headlines, best first; `expand` opens one entry in full, with what it is tied to.
- **Memory fades by what comes after it, not by the calendar.** What is used is fresh again, and what is found together is tied
  together. Fading only lowers an entry's rank: nothing is deleted by it.
- **`grade: 'authoritative'`** is for what would be wrong to forget. It never fades, comes back whole, and has a place on every
  page.
- **`lens: 'lookup'`** finds and changes nothing; **`lens: 'wander'`** finds, then follows every tie, the order of writing
  included.
- **The same words in one scope are one entry.** Writing them again refreshes it: what the write states replaces, what it leaves
  out stays.
- **Valid time is what the writer says.** `validFrom` and `validTo` say when a fact held, and `validity` reads what holds now, on
  a date, or everything. Nothing is guessed from the text.

Without a model it finds by words, not by meaning: "car" does not find "automobile". SQLite runs on the thread that calls it.

## License

MIT
