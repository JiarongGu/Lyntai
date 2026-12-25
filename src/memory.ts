import { agePast, continued, faded, retrievability, salienceOf, tickOf, type Burst } from './decay.ts'
import { matcherOf } from './matching.ts'
import { placesOf, placesReserved, rank, type Candidate } from './ranking.ts'
import { pairsIn } from './search-terms.ts'
import { Store, type Neighbour, type Node, type Seed } from './store.ts'
import { names, subjectPrompt, subjectsIn } from './subjects.ts'
import type {
  Ask, Embedder, ExpandOptions, Lens, MemoryCounts, MemoryItem, MemoryQuery, MemoryRecall, MemoryWrite, Reach, Reading,
  UpdateCandidate, Validity, WalkOptions, WalkStep, WriteResult,
} from './types.ts'
import { walk } from './walk.ts'

const defaultLimit = 10
const defaultPassage = 400
const headlineLength = 120
const maxHops = 2
/** Below this an entry counts as faded. */
const fadedFloor = 0.05
/** Candidates read for each entry asked for, and the most read when entries that no longer hold crowd out those that do. */
const candidatesPerItem = 4
const maxCandidates = 1000
/**
 * Asked in spaceless text, an entry that holds less of the question than this share of what the best one holds is not ranked by
 * it. The words of asking cannot be told from the others there, and so many entries hold one that they would bury the best.
 */
const leastShare = 0.25
/** How many of a recall's entries are tied to one another for having been found together. */
const recalledTogether = 5
/** How near in meaning two entries are to be tied, how many neighbours a write looks at, and a recall. */
const resembling = 0.6
const nearestToWrite = 6
const nearestToQuery = 20
/** Of one subject: how many entries a write is tied to, and how many a query that names it brings. */
const tiedBySubject = 3
const broughtBySubject = 5
const embeddedAtOnce = 32

/** The kinds of tie written here. The first four are the order of writing, which only `wander` follows. */
const ownKinds = ['precedes', 'follows', 'precedes-in-thread', 'follows-in-thread', 'recalled-with', 'resembles', 'shares-subject']
const writingOrder = ownKinds.slice(0, 4)

interface Way {
  /** How many ties away a recall itself goes, and an expansion may go. */
  recallHops: number
  expandHops: number
  without: string[]
  /** Whether one step takes the strongest ties of all kinds together, or of each kind. */
  together: boolean
  /** Whether a subject the query names brings what is about it. */
  subjects: boolean
  ages: boolean
  learns: { recall: boolean; expand: boolean }
}
const plain: Way = {
  recallHops: maxHops, expandHops: maxHops, without: writingOrder, together: true, subjects: true, ages: true,
  learns: { recall: true, expand: true },
}
const lenses: Record<Lens, Way> = {
  lookup: { ...plain, recallHops: 0, expandHops: 0, subjects: false, ages: false, learns: { recall: false, expand: false } },
  wander: { ...plain, recallHops: 0, without: ['resembles'], together: false, subjects: false, learns: { recall: false, expand: true } },
}

export interface MemoryOptions {
  /** Which memory of the file to use: several can share one file, and none sees another's entries. `memory` when left out. */
  engine?: string
  /** Finds entries by meaning, and ties those that resemble one another. */
  embedder?: Embedder
  /** Says what each entry is about, and ties those about the same thing. Asked once for every write. */
  ask?: Ask
  /** The metadata key that names a conversation, so that `wander` can follow one. What was ended in it is only passed in `history`. */
  threadKey?: string
  /** Told when a model function failed, and the memory went on without it. A warning of the process when left out. */
  onModelError?: (error: unknown, during: 'embed' | 'ask') => void
  /** What time it is, for tests. */
  now?: () => Date
}

/** Opens the memory kept in a SQLite file, which may be your application's own, and makes what is missing. */
export function openMemory(path: string, options: MemoryOptions = {}): Memory {
  return new Memory(new Store(path, options.engine ?? 'memory'), options)
}

export class Memory {
  readonly #store: Store
  readonly #options: MemoryOptions
  #burst: Burst | undefined

  constructor(store: Store, options: MemoryOptions) {
    this.#store = store
    this.#options = options
  }

  close(): void {
    this.#store.close()
  }

  /**
   * Stores an entry, or refreshes the one already in these words. What is refused is refused whole: nothing is written.
   *
   * The entry is in the file before a model is asked. This resolves when the models have answered, and what they say was added.
   */
  async remember(write: MemoryWrite): Promise<WriteResult> {
    const { taskKey, scope, content, validFrom, validTo } = write
    if (!content.trim()) throw new TypeError('content is blank')
    if (write.occurrence?.trim() === '') throw new TypeError('occurrence is blank')
    if (validFrom && validTo && validTo < validFrom) throw new RangeError('validTo is before validFrom')
    const { ask } = this.#options
    const prompt = ask && this.#promptFor(write)
    const now = this.#now()
    const replaced = [...new Set(write.supersedes)]
    const burst = continued(this.#burst, now)
    const id = this.#store.transaction(() => {
      const from = startOf(write, now)
      const same = this.#store.inWords(write)
      const held = same.find((n) => overlaps(n.validity, from, validTo))?.id
      const id = this.#store.keep({
        ...write,
        derivedHeadline: write.grade === 'authoritative' ? content : headlineOf(content),
        // what replaces another, or comes back after it had ended, does not reach back before it
        validFromIfUnset: replaced.length > 0 || (same.length > 0 && held === undefined) ? from : undefined,
        now,
        tick: tickOf(burst),
      }, held)
      if (replaced.length > 0) this.#supersede(id, replaced, taskKey, now)
      for (const { to, kind, symmetric } of write.links ?? []) this.#link(this.#own(id, taskKey), to, { kind, symmetric })
      this.#order(id, this.#store.before(id, taskKey, { scope }), 'follows', 'precedes')
      const key = this.#options.threadKey, value = key && write.metadata?.[key]
      if (value) this.#order(id, this.#store.before(id, taskKey, { key, value }), 'follows-in-thread', 'precedes-in-thread')
      return id
    })
    this.#burst = burst

    const [vector, subjects] = await Promise.all([
      this.#embed(content, 'document'),
      ask && this.#orWithout('ask', async () => subjectsIn(await ask(prompt!))),
    ])
    const added = (vector || subjects) && this.#store.attempt(() => this.#add(id, vector, subjects))
    return { id, embedded: added === true && vector !== undefined, annotated: added === true && subjects !== undefined }
  }

  /** Finds what the query matches and what is tied to it, best first, as headlines unless asked for more. */
  async recall(query: MemoryQuery): Promise<MemoryRecall> {
    const way = wayOf(query.lens)
    if ((query.limit ?? defaultLimit) <= 0) return { items: [] }
    const vector = query.query?.trim() ? await this.#embed(query.query, 'query') : undefined
    const { items, used } = this.#store.reading(() => this.#read(query, way, vector))
    // what was found is worth having, though another process should keep the file from learning that it was used
    if (way.learns.recall) this.#store.attempt(() => this.#learn(used), 100)
    return { items }
  }

  #read(query: MemoryQuery, way: Way, vector: Float32Array | undefined): { items: MemoryItem[]; used: Node[] } {
    const { validity = 'current', limit = defaultLimit, detail, query: said = '' } = query
    const now = this.#now()
    const found = this.#gather(query, way, limit, now, vector).filter((c) => admits(validity, c.node.validity, now))
    const ranked = rank(found, way.ages)
    // authoritative entries have places kept for them, after the others, and leave room for what else was found
    const [authoritative, others] = [true, false].map((exact) => ranked.filter((c) => (c.node.grade === 'authoritative') === exact)) as [Found[], Found[]]
    const reserved = placesReserved(authoritative.length, others.filter((c) => c.hop === 0).length, limit, authoritative.some((c) => c.places.length > 0))
    const page = [...others.slice(0, limit - reserved), ...authoritative.slice(0, reserved)]
    const matcher = matcherOf(said, found.map((c) => c.node))
    const items = within(query.charBudget, page.map(({ node, relevance, reach }) => ({
      ...itemOf(node, { full: detail === 'full', relevance, reach }),
      score: matcher ? matcher.score(node) : undefined,
      passage: matcher && detail === 'matching' ? matcher.passage(node.content, query.passageLength ?? defaultPassage) : undefined,
    })))
    const stated = this.#store.among(items.map((i) => i.id), ownKinds)
    for (const item of items) {
      const links = stated.filter((l) => l.from === item.id).map(({ to, kind }) => ({ to, kind }))
      if (links.length > 0) item.links = links
    }
    return { items, used: page.map((c) => c.node).filter((n) => items.some((i) => i.id === n.id)) }
  }

  /** Opens one entry in full, whether or not it still holds, followed by what it is tied to. Nothing when there is no such entry. */
  async expand(id: number, options: ExpandOptions = {}): Promise<MemoryRecall> {
    return this.#expand(id, options, wayOf(options.lens).learns.expand)
  }

  /** Recalls, then opens what each step found and goes on from what that brings, until nothing new comes or you stop. */
  walk(query: MemoryQuery, options: WalkOptions = {}): AsyncGenerator<WalkStep, void> {
    // what the walk opens of itself is not remembered better for it; what you choose is
    const learns = options.choose !== undefined && wayOf(query.lens).learns.expand
    const { taskKey, validity, lens, detail } = query
    const { hops } = options
    return walk(() => this.recall(query), (id) =>
      this.#expand(id, { taskKey, validity, lens, hops, detail: detail === 'full' ? 'full' : 'headline' }, learns), options)
  }

  /** States what one entry has to do with another. Stated again, the tie weighs more. */
  async link(from: number, to: number, how: { kind: string; weight?: number; symmetric?: boolean }): Promise<void> {
    const node = this.#store.node(from)
    if (!node) throw new RangeError(`there is no entry ${from}`)
    this.#store.transaction(() => this.#link(node, to, { ...how, adds: true }))
  }

  /** Ends an entry nothing replaces, now or at another time. It stays as history. False when it had been ended before. */
  async end(id: number, { taskKey, reason, at = this.#now() }: { taskKey: string; reason: string; at?: Date }): Promise<boolean> {
    if (!reason.trim()) throw new TypeError('reason is blank')
    const { validity } = this.#own(id, taskKey)
    if (validity?.from && at < validity.from) throw new RangeError(`entry ${id} had not begun by then`)
    return this.#store.end(id, reason.trim(), at)
  }

  /** The entries that hold now and may be what this write is a new version of, the likeliest first. Changes nothing. */
  async findUpdates(write: Pick<MemoryWrite, 'taskKey' | 'scope' | 'content' | 'occurrence'>, limit = defaultLimit): Promise<UpdateCandidate[]> {
    const vector = await this.#embed(write.content, 'document')
    return this.#store.reading(() => this.#updatesOf(write, limit, vector))
  }

  #updatesOf(write: Pick<MemoryWrite, 'taskKey' | 'scope' | 'content' | 'occurrence'>, limit: number, vector: Float32Array | undefined): UpdateCandidate[] {
    const { taskKey, scope, content } = write
    const now = this.#now()
    const window = Math.max(limit * 5, 20)
    const self = this.#store.inWords(write).find((n) => overlaps(n.validity, now, undefined))?.id
    const found = new Map<number, { node: Node; score: number; byWords: boolean; byMeaning: boolean }>()
    for (const seed of this.#store.seed(taskKey, scope, content, window)) {
      if (seed.matched) found.set(seed.id, { node: seed, score: seed.relevance, byWords: true, byMeaning: false })
    }
    for (const { id, score } of vector ? this.#nearest(vector, taskKey, scope, window + 1) : []) {
      if (score < resembling) continue
      const words = found.get(id)
      found.set(id, { node: words?.node ?? this.#store.node(id)!, score: Math.max(score, words?.score ?? 0), byWords: !!words, byMeaning: true })
    }
    return [...found.values()]
      .filter(({ node }) => node.id !== self && admits('current', node.validity, now))
      .sort((a, b) => Number(b.byMeaning) - Number(a.byMeaning) || b.score - a.score || b.node.id - a.node.id)
      .slice(0, limit)
      .map(({ node, score, byWords, byMeaning }) => ({ item: itemOf(node, { full: true, relevance: score }), byWords, byMeaning }))
  }

  /**
   * Deletes a scope, or the whole task without one: entries, history, ties and vectors. Says how many entries went. While the file
   * is open their words may still stand in it, or in the `-wal` file beside it.
   */
  async forget(taskKey: string, scope?: string): Promise<number> {
    return this.#store.transaction(() => this.#store.forget(taskKey, scope))
  }

  /**
   * Deletes what has surely faded below a retrievability, 0.05 when left out, and what was last written before a date. Never what is
   * authoritative, nor history. It keeps an entry as long as strong ties could still hold it, so `count` may call more faded.
   */
  async prune(taskKey: string, { scope, below = fadedFloor, before }: { scope?: string; below?: number; before?: Date } = {}): Promise<number> {
    if (!(below >= 0 && below <= 1)) throw new RangeError('below lies between 0 and 1')
    return this.#store.prune(taskKey, scope, agePast(below), before)
  }

  async count(taskKey: string, scope?: string): Promise<MemoryCounts> {
    const nodes = this.#store.nodes(taskKey, scope)
    return {
      entries: nodes.length,
      authoritative: nodes.filter((n) => n.grade === 'authoritative').length,
      faded: nodes.filter((n) => !n.validity?.end && remembered(n) < fadedFloor).length,
      ...this.#store.counts(taskKey, scope),
    }
  }

  /** Embeds what has no vector of the present model: after the model changed, or failed, or came later than the entries. */
  async reindex(taskKey?: string): Promise<{ embedded: number; failed: number }> {
    const { embedder } = this.#options
    if (!embedder) throw new Error('there is no embedder to reindex with')
    const done = { embedded: 0, failed: 0 }
    for (let after = 0; ;) {
      const batch = this.#store.unembedded(embedder.model, taskKey, after, embeddedAtOnce)
      if (batch.length === 0) return done
      const vectors = await this.#vectors(batch.map((e) => e.content), 'document')
      if (vectors) this.#store.transaction(() => batch.forEach((e, i) => this.#store.keepVector(e.id, embedder.model, vectors[i]!)))
      done[vectors ? 'embedded' : 'failed'] += batch.length
      after = batch.at(-1)!.id
    }
  }

  #expand(id: number, options: ExpandOptions, learns: boolean): MemoryRecall {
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
    if (learns) this.#store.attempt(() => this.#learn([node]), 100)
    return { items: within(options.charBudget, items) }
  }

  #supersede(by: number, replaced: number[], taskKey: string, now: Date): void {
    const { validity } = this.#store.node(by)!
    const start = validity?.from ?? now
    if (validity?.endedReason !== undefined || (validity?.end && validity.end <= start)) {
      throw new Error(`entry ${by} has an end of its own by then, so it can replace nothing`)
    }
    const after = new Set<number>()
    for (let next = validity?.supersededBy; next !== undefined && !after.has(next); next = this.#store.node(next)?.validity?.supersededBy) after.add(next)
    for (const id of replaced) {
      if (id === by) throw new RangeError(`entry ${id} cannot replace itself`)
      if (after.has(id)) throw new Error(`entry ${id} replaces entry ${by}, and cannot be replaced by it; end it, or give the other a later start`)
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

  #link(from: Node, to: number, { kind, weight, symmetric, adds }: { kind: string; weight?: number; symmetric?: boolean; adds?: boolean }): void {
    if (ownKinds.includes(kind)) throw new RangeError(`ties of kind '${kind}' are written by the memory itself; name a kind of your own`)
    if (this.#own(to, from.taskKey).id === from.id) throw new RangeError(`entry ${to} cannot be linked to itself`)
    this.#store.tie({ from: from.id, to, kind, weight, adds })
    if (symmetric) this.#store.tie({ from: to, to: from.id, kind, weight, adds })
  }

  #tieBothWays(a: number, b: number, kind: string, adds = false): void {
    this.#store.tie({ from: a, to: b, kind, adds })
    this.#store.tie({ from: b, to: a, kind, adds })
  }

  /** Ties an entry to the one before it. The order of writing says nothing of either, so it does not keep them remembered. */
  #order(id: number, before: number | undefined, follows: string, precedes: string): void {
    if (before === undefined) return
    this.#store.tie({ from: id, to: before, kind: follows, connects: false })
    this.#store.tie({ from: before, to: id, kind: precedes, connects: false })
  }

  /** Reads more candidates for as long as entries outside the reading fill the places of those inside it. */
  #gather(query: MemoryQuery, way: Way, limit: number, now: Date, vector: Float32Array | undefined): Found[] {
    const { taskKey, scope, validity = 'current' } = query
    const wanted = limit * candidatesPerItem
    const inside = (seeds: Seed[]) => seeds.filter((s) => admits(validity, s.validity, now))
    for (let window = wanted; ;) {
      const channels = [this.#store.seed(taskKey, scope, query.query, window)]
      if (way.subjects && query.query) channels.push(this.#named(query.query, taskKey, scope).slice(0, window))
      if (vector) channels.push(this.#alike(vector, taskKey, scope, Math.min(nearestToQuery, window)))
      const wider = Math.min(window * 4, maxCandidates)
      const crowded = channels.some((c) => c.length >= window && inside(c).length < Math.min(c.length, wanted))
      if (!crowded || wider <= window) {
        const share = query.query && pairsIn(query.query).length > 0 ? leastShare : 0
        return this.#follow(channels, inside, share, taskKey, way, wanted)
      }
      window = wider
    }
  }

  /** What is about a subject the query names. */
  #named(query: string, taskKey: string, scope: string | undefined): Seed[] {
    const about = this.#store.subjects(taskKey, scope, 256).filter((s) => names(query, s))
      .flatMap((s) => this.#store.about(s, taskKey, scope, broughtBySubject))
    return [...new Set(about)].map((id) => ({ ...this.#store.node(id)!, relevance: 0, matched: false }))
  }

  /** What is near the query in meaning. */
  #alike(vector: Float32Array, taskKey: string, scope: string | undefined, limit: number): Seed[] {
    return this.#nearest(vector, taskKey, scope, limit)
      .map(({ id, score }) => ({ ...this.#store.node(id)!, relevance: Math.min(Math.max(score, 0), 1), matched: true }))
  }

  /** The seeds, with their places in each channel among those the reading admits, and what the way brings from them. */
  #follow(channels: Seed[][], inside: (seeds: Seed[]) => Seed[], share: number, taskKey: string, way: Way, wanted: number): Found[] {
    const found = new Map<number, Found>()
    for (const seeds of channels) {
      for (const s of seeds) if (!found.has(s.id)) found.set(s.id, foundOf(s, 0, s.relevance))
      const least = share * Math.max(...inside(seeds).map((s) => s.wordWeight ?? 0))
      const matched = inside(seeds).filter((s) => s.matched && (s.wordWeight ?? least) >= least)
      const places = placesOf(matched.map((s) => -s.relevance))
      // a channel that finds all of them alike has no opinion of their order
      if (matched.length === 1 || new Set(places).size > 1) matched.forEach((s, i) => found.get(s.id)!.places.push(places[i]!))
    }
    let frontier = [...found.keys()]
    for (let hop = 1; hop <= way.recallHops && frontier.length > 0; hop++) {
      const reached = this.#step(frontier, taskKey, way, wanted)
      frontier = []
      for (const next of reached) {
        if (found.has(next.id)) continue
        const origin = found.get(next.from)!.reach?.origin ?? next.from
        found.set(next.id, { ...foundOf(next, hop, 0), reach: reachOf(next, hop, origin) })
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
    for (const node of living) if (node.grade === 'associative') this.#store.touch(node.id)
    for (const [i, a] of together.entries()) {
      for (const b of together.slice(i + 1)) this.#tieBothWays(a.id, b.id, 'recalled-with', true)
    }
  }

  /** Adds to an entry what the models said of it, and ties it to what they say it is like. False when it was forgotten meanwhile. */
  #add(id: number, vector: Float32Array | undefined, subjects: string[] = []): boolean {
    const node = this.#store.node(id)
    if (!node) return false
    const { taskKey, scope } = node
    if (vector) {
      const near = this.#nearest(vector, taskKey, scope, nearestToWrite).filter((n) => n.id !== id)
      this.#store.keepVector(id, this.#options.embedder!.model, vector, salienceOf(near.map((n) => n.score)))
      for (const { id: to, score } of near) if (score >= resembling) this.#tieBothWays(id, to, 'resembles')
    }
    if (subjects.length > 0) this.#store.keepSubjects(id, subjects)
    const sharing = subjects.flatMap((s) => this.#store.about(s, taskKey, scope, tiedBySubject + 1).filter((to) => to !== id).slice(0, tiedBySubject))
    for (const to of new Set(sharing)) this.#tieBothWays(id, to, 'shares-subject')
    return true
  }

  #now(): Date {
    return this.#options.now?.() ?? new Date()
  }

  #nearest(vector: Float32Array, taskKey: string, scope: string | undefined, limit: number): { id: number; score: number }[] {
    return this.#store.nearest(vector, this.#options.embedder!.model, taskKey, scope, limit)
  }

  async #embed(text: string, role: 'document' | 'query'): Promise<Float32Array | undefined> {
    return (await this.#vectors([text], role))?.[0]
  }

  /** Nothing when there is no embedder, or it failed: a memory without its model still remembers and finds by words. */
  async #vectors(texts: string[], role: 'document' | 'query'): Promise<Float32Array[] | undefined> {
    const { embedder } = this.#options
    return embedder && this.#orWithout('embed', async () => {
      const vectors = (await embedder.embed(texts, role)).map((v) => Float32Array.from(v))
      if (vectors.length !== texts.length || !vectors.every((v) => v.length > 0 && v.every(Number.isFinite))) {
        throw new Error(`the embedder did not give ${texts.length} vectors of finite numbers`)
      }
      return vectors
    })
  }

  /** Asks what a write is about, given what was written before it. */
  #promptFor({ taskKey, scope, content }: MemoryWrite): { system: string; user: string } {
    const recent = this.#store.seed(taskKey, scope, undefined, 8).map((s) => s.content)
    return subjectPrompt(content, this.#store.subjects(taskKey, scope, 24), recent)
  }

  async #orWithout<T>(during: 'embed' | 'ask', call: () => Promise<T>): Promise<T | undefined> {
    try {
      return await call()
    } catch (error) {
      const { onModelError = (e) => process.emitWarning(`lyntai went on without its model: ${during} failed: ${e}`) } = this.#options
      try { onModelError(error, during) } catch (failed) { process.emitWarning(`lyntai: onModelError itself failed: ${failed}`) }
      return undefined
    }
  }
}

interface Found extends Candidate {
  node: Node
  reach?: Reach
}

const foundOf = (node: Node, hop: number, relevance: number): Found =>
  ({ id: node.id, node, hop, relevance, places: [], retrievability: remembered(node) })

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
  occurrence: node.occurrence,
  validity: node.validity,
  revision: node.revision,
  reach,
})

/** Leaves out what does not fit, though never the first or an authoritative one. A later, shorter one may still fit. */
function within(budget: number | undefined, items: MemoryItem[]): MemoryItem[] {
  if (budget === undefined) return items
  let spent = 0
  return items.filter((item, i) => {
    const cost = item.content?.length ?? item.headline.length + (item.passage?.text.length ?? 0)
    const fits = i === 0 || item.grade === 'authoritative' || spent + cost <= budget
    if (fits) spent += cost
    return fits
  })
}

function wayOf(lens: Lens | undefined): Way {
  const way = lens === undefined ? plain : lenses[lens]
  if (!way) throw new RangeError(`there is no lens '${lens}'`)
  return way
}

/** Since when a write says it holds: now, unless it says so or speaks of a time that is over. */
const startOf = ({ validFrom, validTo }: MemoryWrite, now: Date): Date | undefined =>
  validFrom ?? (validTo && validTo <= now ? undefined : now)

/** Whether an entry held at some time from `from` to `to`. The same words about another time are another entry. */
const overlaps = (held: Validity | undefined, from: Date | undefined, to: Date | undefined): boolean =>
  !(held?.end && from && held.end <= from) && !(held?.from && to && to <= held.from)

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
