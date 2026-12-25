import { continued, faded, retrievability, tickOf, type Burst } from './decay.ts'
import { placesOf, rank, type Candidate } from './ranking.ts'
import { Store, type Neighbour, type Node, type Seed } from './store.ts'
import type { ExpandOptions, Lens, MemoryItem, MemoryQuery, MemoryRecall, MemoryWrite, Reach, Reading, Validity } from './types.ts'

const defaultLimit = 10
const headlineLength = 120
const maxHops = 2
/** Candidates read for each entry asked for, and the most read when entries that no longer hold crowd out those that do. */
const candidatesPerItem = 4
const maxCandidates = 1000
/** How many of a recall's entries are tied to one another for having been found together. */
const recalledTogether = 5

/** The kinds of tie written here. The first two are the order of writing, which only `wander` follows. */
const ownKinds = ['precedes', 'follows', 'recalled-with']
const writingOrder = ownKinds.slice(0, 2)

interface Way {
  /** How many ties away a recall itself goes, and an expansion may go. */
  recallHops: number
  expandHops: number
  without: string[]
  /** Whether one step takes the strongest ties of all kinds together, or of each kind. */
  together: boolean
  ages: boolean
  learns: { recall: boolean; expand: boolean }
}
const plain: Way = {
  recallHops: maxHops, expandHops: maxHops, without: writingOrder, together: true, ages: true, learns: { recall: true, expand: true },
}
const lenses: Record<Lens, Way> = {
  lookup: { ...plain, recallHops: 0, expandHops: 0, ages: false, learns: { recall: false, expand: false } },
  wander: { ...plain, recallHops: 0, without: ['resembles'], together: false, learns: { recall: false, expand: true } },
}

export interface MemoryOptions {
  /** Which memory of the file to use: several can share one file, and none sees another's entries. `memory` when left out. */
  engine?: string
  /** What time it is, for tests. */
  now?: () => Date
}

/** Opens the memory kept in a SQLite file, which may be your application's own, and makes what is missing. */
export function openMemory(path: string, options: MemoryOptions = {}): Memory {
  return new Memory(new Store(path, options.engine ?? 'memory'), options.now ?? (() => new Date()))
}

export class Memory {
  readonly #store: Store
  readonly #now: () => Date
  #burst: Burst | undefined

  constructor(store: Store, now: () => Date) {
    this.#store = store
    this.#now = now
  }

  close(): void {
    this.#store.close()
  }

  /** Stores an entry, or refreshes the one already in these words. What is refused is refused whole: nothing is written. */
  async remember(write: MemoryWrite): Promise<{ id: number }> {
    const { taskKey, scope, content, validFrom, validTo } = write
    if (!content.trim()) throw new TypeError('content is blank')
    if (validFrom && validTo && validTo < validFrom) throw new RangeError('validTo is before validFrom')
    const now = this.#now()
    const replaced = [...new Set(write.supersedes)]
    const burst = continued(this.#burst, now)
    const written = this.#store.transaction(() => {
      const id = this.#store.upsert({
        ...write,
        derivedHeadline: write.grade === 'authoritative' ? content : headlineOf(content),
        validFromIfUnset: replaced.length > 0 ? now : undefined,
        now,
        tick: tickOf(burst),
      })
      if (replaced.length > 0) this.#supersede(id, replaced, taskKey, now)
      for (const link of write.links ?? []) {
        if (ownKinds.includes(link.kind)) throw new RangeError(`ties of kind '${link.kind}' are written by the memory itself; name a kind of your own`)
        this.#own(link.to, taskKey)
        if (link.to === id) throw new RangeError(`entry ${id} cannot be linked to itself`)
        this.#store.tie({ from: id, to: link.to, kind: link.kind, connects: true, adds: false })
        if (link.symmetric) this.#store.tie({ from: link.to, to: id, kind: link.kind, connects: true, adds: false })
      }
      const before = this.#store.before(id, taskKey, scope)
      if (before !== undefined) {
        this.#store.tie({ from: id, to: before, kind: 'follows', connects: false, adds: false })
        this.#store.tie({ from: before, to: id, kind: 'precedes', connects: false, adds: false })
      }
      return { id }
    })
    this.#burst = burst
    return written
  }

  /** Finds what the query's words match and what is tied to it, best first, as headlines unless asked for in full. */
  async recall(query: MemoryQuery): Promise<MemoryRecall> {
    const way = wayOf(query.lens)
    const limit = query.limit ?? defaultLimit
    if (limit <= 0) return { items: [] }
    const { validity = 'current' } = query
    const now = this.#now()
    const found = this.#gather(query, way, limit, now).filter((c) => admits(validity, c.node.validity, now))
    const ranked = rank(found, way.ages)
    // authoritative entries take places inside the limit, after the others, so that none is ever crowded out
    const reserved = ranked.filter((c) => c.node.grade === 'authoritative').slice(0, limit)
    const page = [...ranked.filter((c) => !reserved.includes(c)).slice(0, limit - reserved.length), ...reserved]
    const items = page.map((c) => itemOf(c.node, { full: query.detail === 'full', relevance: c.relevance, reach: c.reach }))
    if (way.learns.recall) this.#learn(page.map((c) => c.node))
    return { items }
  }

  /** Opens one entry in full, whether or not it still holds, followed by what it is tied to. Nothing when there is no such entry. */
  async expand(id: number, options: ExpandOptions = {}): Promise<MemoryRecall> {
    const way = wayOf(options.lens)
    const { validity = 'current', kinds } = options
    const node = this.#store.node(id)
    if (!node || (options.taskKey !== undefined && options.taskKey !== node.taskKey)) return { items: [] }
    const now = this.#now()
    const items = [itemOf(node, { full: true, relevance: 1 })]
    const seen = new Set([id])
    let frontier = [id]
    for (let steps = 1; steps <= Math.min(options.hops ?? 1, way.expandHops) && frontier.length > 0; steps++) {
      const reached = this.#step(frontier, node.taskKey, way, defaultLimit, kinds).filter((n) => !seen.has(n.id) && seen.add(n.id))
      for (const next of reached.filter((n) => admits(validity, n.validity, now))) {
        items.push(itemOf(next, { full: options.detail === 'full', relevance: 0, reach: reachOf(next, steps, id) }))
      }
      frontier = reached.map((n) => n.id)
    }
    if (way.learns.expand) this.#learn([node])
    return { items }
  }

  #supersede(by: number, replaced: number[], taskKey: string, now: Date): void {
    const { validity } = this.#store.node(by)!
    const start = validity?.from ?? now
    if (validity?.endedReason !== undefined || (validity?.end && validity.end <= start)) {
      throw new Error(`these words are entry ${by}, which has ended, so it can replace nothing; say it in other words`)
    }
    for (const id of replaced) {
      if (id === by) throw new RangeError(`entry ${id} cannot replace itself`)
      const { validity: held } = this.#own(id, taskKey)
      if (held?.supersededBy !== undefined && held.supersededBy !== by && this.#store.node(held.supersededBy)) {
        throw new Error(`entry ${id} was already replaced by entry ${held.supersededBy}; replace that one instead`)
      }
      if (held?.from && start < held.from) throw new RangeError(`entry ${id} began after the entry that would replace it`)
      this.#store.supersede(id, by, start)
    }
  }

  #own(id: number, taskKey: string): Node {
    const node = this.#store.node(id)
    if (node?.taskKey !== taskKey) throw new RangeError(`there is no entry ${id} in task '${taskKey}'`)
    return node
  }

  /** Reads more candidates for as long as entries outside the reading fill the places of those inside it. */
  #gather(query: MemoryQuery, way: Way, limit: number, now: Date): Found[] {
    const wanted = limit * candidatesPerItem
    for (let window = wanted; ; ) {
      const seeds = this.#store.seed(query.taskKey, query.scope, query.query, window)
      const inside = seeds.filter((s) => admits(query.validity ?? 'current', s.validity, now))
      const wider = Math.min(window * 4, maxCandidates)
      const crowded = seeds.length >= window && inside.length < seeds.length && inside.length < wanted
      if (!crowded || wider <= window) return this.#follow(seeds, inside, query.taskKey, way, wanted)
      window = wider
    }
  }

  /** The seeds, with their places among those the reading admits, and what the way brings from them. */
  #follow(seeds: Seed[], inside: Seed[], taskKey: string, way: Way, wanted: number): Found[] {
    const matched = inside.filter((s) => s.matched)
    const places = placesOf(matched.map((s) => -s.relevance))
    const found = new Map<number, Found>(seeds.map((s) => {
      const place = places[matched.indexOf(s)]
      return [s.id, foundOf(s, 0, s.relevance, place === undefined ? [] : [place])]
    }))
    let frontier = [...found.keys()]
    for (let hop = 1; hop <= way.recallHops && frontier.length > 0; hop++) {
      const reached = this.#step(frontier, taskKey, way, wanted).filter((n) => !found.has(n.id))
      frontier = []
      for (const next of reached) {
        if (found.has(next.id)) continue
        const origin = found.get(next.from)!.reach?.origin ?? next.from
        found.set(next.id, { ...foundOf(next, hop, 0, []), reach: reachOf(next, hop, origin) })
        frontier.push(next.id)
      }
    }
    return [...found.values()]
  }

  /** What the entries are tied to, the ties that still weigh most first. */
  #step(from: number[], taskKey: string, way: Way, limit: number, kinds?: string[]): Neighbour[] {
    const limits = { kinds, without: kinds ? [] : way.without, perKind: limit, total: way.together ? limit : limit * 8 }
    return this.#store.neighbours(from, taskKey, limits)
      .sort((a, b) => faded(b.weight, b.tieAge) - faded(a.weight, a.tieAge) || b.id - a.id)
  }

  /** What was used is fresh again, and what was found together is tied. History is read without being brought back. */
  #learn(nodes: Node[]): void {
    const living = nodes.filter((n) => !n.validity?.end)
    const together = living.slice(0, recalledTogether)
    this.#store.transaction(() => {
      for (const node of living) if (node.grade === 'associative') this.#store.touch(node.id)
      for (const [i, a] of together.entries()) {
        for (const b of together.slice(i + 1)) {
          this.#store.tie({ from: a.id, to: b.id, kind: 'recalled-with', connects: true, adds: true })
          this.#store.tie({ from: b.id, to: a.id, kind: 'recalled-with', connects: true, adds: true })
        }
      }
    })
  }
}

interface Found extends Candidate {
  node: Node
  reach?: Reach
}

const foundOf = (node: Node, hop: number, relevance: number, places: number[]): Found =>
  ({ id: node.id, node, hop, relevance, places, retrievability: remembered(node) })

const remembered = (node: Node): number => (node.grade === 'authoritative' ? 1 : retrievability(node))

const reachOf = (next: Neighbour, steps: number, origin: number): Reach =>
  ({ steps, origin, from: next.from, kind: next.kind, weight: next.weight })

const itemOf = (node: Node, { full, relevance, reach }: { full: boolean; relevance: number; reach?: Reach }): MemoryItem => ({
  id: node.id,
  headline: node.headline,
  content: full || node.grade === 'authoritative' ? node.content : undefined,
  grade: node.grade,
  relevance,
  retrievability: remembered(node),
  degree: node.degree,
  metadata: node.metadata,
  validity: node.validity,
  revision: node.revision,
  reach,
})

function wayOf(lens: Lens | undefined): Way {
  const way = lens === undefined ? plain : lenses[lens]
  if (!way) throw new RangeError(`there is no lens '${lens}'`)
  return way
}

function admits(reading: Reading, validity: Validity | undefined, now: Date): boolean {
  if (reading === 'history' || !validity) return true
  const at = reading === 'current' ? now : reading
  return (!validity.from || validity.from <= at) && (!validity.end || at < validity.end)
}

/** The start of the content on one line, cut at a space where there is one near enough, and never inside a character. */
function headlineOf(content: string): string {
  const line = content.replace(/\r\n|[\n\r\f\v\x1c-\x1e\x85\u2028\u2029]/g, ' ').trim()
  if (line.length <= headlineLength) return line
  let cut = line.lastIndexOf(' ', headlineLength)
  if (cut < headlineLength / 2) {
    cut = 0
    for (const { segment } of new Intl.Segmenter().segment(line)) {
      if (cut + segment.length > headlineLength) break
      cut += segment.length
    }
  }
  return `${line.slice(0, cut || headlineLength).trimEnd()}…`
}
