import { createHash } from 'node:crypto'
import type { DatabaseSync, SQLInputValue, StatementSync } from 'node:sqlite'
import type { Tick } from './decay.ts'
import { placesReserved } from './ranking.ts'
import { indexPairs, openDatabase } from './schema.ts'
import { pairsIn, wordsIn } from './search-terms.ts'
import type { Grade, Validity } from './types.ts'

const ties = 'FROM lyntai_memory_edge e WHERE e.from_id = n.id AND e.connects = 1'
const columns = `n.id, n.task_key, n.scope, n.headline, n.content, n.occurrence, n.grade, n.metadata, n.stability, n.salience,
  n.valid_from, n.valid_to, n.superseded_by, n.superseded_at, n.ended_reason, n.revision,
  p.position - n.last_recalled_position AS age,
  (SELECT COUNT(*) ${ties}) AS degree,
  (SELECT COALESCE(SUM(e.weight), 0) ${ties}) AS strength,
  (SELECT COALESCE(p.position - MAX(e.strengthened_position), 0) ${ties}) AS strength_age`
const inTask = 'n.engine = @engine AND n.task_key = @taskKey AND (@scope IS NULL OR n.scope = @scope)'
const latest = 'n.salience DESC, n.last_recalled_position DESC, n.id DESC'
const position = '(SELECT position FROM lyntai_memory_position WHERE engine = @engine)'

const grades: Record<Grade, number> = { associative: 1, authoritative: 2 }

export interface Node {
  id: number
  taskKey: string
  scope: string
  headline: string
  content: string
  occurrence?: string
  grade: Grade
  metadata?: Record<string, string>
  stability: number
  salience: number
  age: number
  degree: number
  strength: number
  strengthAge: number
  validity?: Validity
  revision: number
}

export interface Seed extends Node {
  relevance: number
  /** False for an entry that came without matching: an authoritative one, or one only a subject brought. */
  matched: boolean
  /** How much of the query's words it holds, a rare one counting for more. Only for comparing what one query found. */
  wordWeight?: number
}

export interface Neighbour extends Node {
  from: number
  kind: string
  weight: number
  tieAge: number
}

/** What makes two writes one entry, as long as they speak of the same time. */
export interface Identity {
  taskKey: string
  scope: string
  content: string
  occurrence?: string
}

export interface NodeWrite extends Identity {
  headline?: string
  derivedHeadline: string
  grade?: Grade
  metadata?: Record<string, string>
  validFrom?: Date
  /** Where it starts if neither the write nor the stored entry says. */
  validFromIfUnset?: Date
  validTo?: Date
  now: Date
  tick: Tick
}

export interface Tie {
  from: number
  to: number
  kind: string
  weight?: number
  /** Whether it counts among the ties that keep an entry remembered. True when left out. */
  connects?: boolean
  /** Whether writing it again adds to its weight. False when left out. */
  adds?: boolean
}

type Row = Record<string, any>

export class Store {
  readonly #db: DatabaseSync
  readonly #engine: string
  readonly #statements = new Map<string, StatementSync>()

  constructor(path: string, engine: string) {
    this.#db = openDatabase(path)
    this.#engine = engine
  }

  close(): void {
    this.#db.close()
  }

  /** Runs `work` over one state of the file, whatever another process does meanwhile. Waits for nobody. */
  reading<T>(work: () => T): T {
    return this.transaction(work, 'BEGIN')
  }

  /** Runs what can be done without, whole or not at all: not when the file is closed, or stays locked for longer than `wait`. */
  attempt<T>(work: () => T, wait = 5000): T | undefined {
    if (!this.#db.isOpen) return undefined
    this.#db.exec(`PRAGMA busy_timeout = ${wait}`)
    try {
      return this.transaction(work)
    } catch (error) {
      if ((error as { code?: string }).code !== 'ERR_SQLITE_ERROR') throw error
      return undefined
    } finally {
      this.#db.exec('PRAGMA busy_timeout = 5000')
    }
  }

  /** Runs `work` whole or not at all. */
  transaction<T>(work: () => T, begin = 'BEGIN IMMEDIATE'): T {
    this.#db.exec(begin)
    try {
      const result = work()
      this.#db.exec('COMMIT')
      return result
    } catch (error) {
      if (this.#db.isTransaction) this.#db.exec('ROLLBACK')
      throw error
    }
  }

  /** Stores an entry, or refreshes the one held: what the write states replaces, what it leaves out stays. */
  keep(write: NodeWrite, held: number | undefined): number {
    const id = this.#keep(write, held)
    if (held === undefined || write.headline !== undefined) indexPairs(this.#db, id)
    return id
  }

  #keep(write: NodeWrite, held: number | undefined): number {
    this.#run(`INSERT INTO lyntai_memory_position (engine, position) VALUES (@engine, @advance)
      ON CONFLICT (engine) DO UPDATE SET position = position + @advance`, { advance: write.tick.advance })
    const values = {
      id: held,
      taskKey: write.taskKey,
      scope: write.scope,
      headline: write.headline,
      derivedHeadline: write.derivedHeadline,
      content: write.content,
      hash: hashOf(write),
      occurrence: write.occurrence,
      grade: write.grade && grades[write.grade],
      metadata: metadataText(write.metadata),
      now: timeText(write.now),
      stability: write.tick.stability,
      validFrom: timeText(write.validFrom),
      validFromIfUnset: timeText(write.validFromIfUnset),
      validTo: timeText(write.validTo),
    }
    if (held === undefined) {
      // the entry last begun has the key of the words, and one before it makes way
      this.#run(`UPDATE lyntai_memory_node SET content_hash = content_hash || '#' || id
        WHERE engine = @engine AND task_key = @taskKey AND scope = @scope AND content_hash = @hash`, values)
      return this.#get(`INSERT INTO lyntai_memory_node (engine, task_key, scope, headline, content, content_hash, occurrence, grade,
          metadata, created_at, written_at, last_recalled_position, stability, valid_from, valid_to)
        VALUES (@engine, @taskKey, @scope, COALESCE(@headline, @derivedHeadline), @content, @hash, @occurrence, COALESCE(@grade, 1),
          @metadata, @now, @now, ${position}, @stability, COALESCE(@validFrom, @validFromIfUnset), @validTo)
        RETURNING id`, values)!.id
    }
    // an entry that was ended keeps the time it held
    const validFrom = 'CASE WHEN ended_reason IS NULL THEN COALESCE(@validFrom, valid_from, @validFromIfUnset) ELSE valid_from END'
    const validTo = 'CASE WHEN ended_reason IS NULL THEN COALESCE(@validTo, valid_to) ELSE valid_to END'
    this.#run(`UPDATE lyntai_memory_node SET
        last_recalled_position = ${position},
        headline = COALESCE(@headline, headline),
        grade = COALESCE(@grade, grade),
        metadata = COALESCE(@metadata, metadata),
        written_at = @now,
        valid_from = ${validFrom},
        valid_to = ${validTo},
        revision = revision + (COALESCE(@headline, headline) IS NOT headline OR COALESCE(@grade, grade) IS NOT grade
          OR COALESCE(@metadata, metadata) IS NOT metadata OR ${validFrom} IS NOT valid_from OR ${validTo} IS NOT valid_to)
      WHERE id = @id`, values)
    return held
  }

  node(id: number): Node | undefined {
    const row = this.#get(`${select()} WHERE n.id = @id AND n.engine = @engine`, { id })
    return row && nodeOf(row)
  }

  /** The entries in these words, the one last begun first. */
  inWords(identity: Identity): Node[] {
    const { taskKey, scope } = identity
    // '$' comes right after the '#' that marks one that made way, so this is a range of the index
    return this.#all(`${select()} WHERE n.engine = @engine AND n.task_key = @taskKey AND n.scope = @scope
      AND n.content_hash >= @hash AND n.content_hash < @hash || '$' ORDER BY n.id DESC`, { taskKey, scope, hash: hashOf(identity) }).map(nodeOf)
  }

  nodes(taskKey: string, scope: string | undefined): Node[] {
    return this.#all(`${select()} WHERE ${inTask}`, { taskKey, scope }).map(nodeOf)
  }

  /** What the query matches, best first, with authoritative entries ahead; what was used last when there is no query. */
  seed(taskKey: string, scope: string | undefined, query: string | undefined, limit: number): Seed[] {
    const where = { taskKey, scope, limit }
    const said = query?.trim()
    const hits = said ? this.#matching(said, where) : this.#best(undefined, latest, where)
    const found = new Set(hits.map((h) => h.id))
    const authoritative = [
      ...hits.filter((h) => h.grade === 2),
      ...this.#all(`${select()} WHERE ${inTask} AND n.grade = 2 ORDER BY ${latest} LIMIT @limit`, where)
        .filter((row) => !found.has(row.id))
        .map((row) => ({ ...row, matched: 0 })),
    ]
    const others = hits.filter((h) => h.grade !== 2)
    const reserved = placesReserved(authoritative.length, others.length, limit)
    return seedsOf([...authoritative.slice(0, reserved), ...others.slice(0, limit - reserved)])
  }

  #matching(said: string, where: Row): Row[] {
    const words = wordsIn(said), pairs = pairsIn(said).slice(0, 256)
    const indexes = [
      ...(words.length > 0 ? ['lyntai_memory_node_fts'] : []),
      ...(pairs.length > 0 ? ['lyntai_memory_node_pairs'] : []),
    ]
    const any = (terms: string[]) => terms.map((t) => `"${t.replaceAll('"', '""')}"`).join(' OR ')
    const matches = indexes.map((index) => `SELECT rowid AS id, rank AS score FROM ${index} WHERE ${index} MATCH @${index}`)
    const hits = matches.length === 0 ? [] : this.#best(
      `SELECT id, SUM(score) AS score FROM (${matches.join(' UNION ALL ')}) GROUP BY id`, 'n.salience DESC, n.id DESC',
      { ...where, lyntai_memory_node_fts: any(words), lyntai_memory_node_pairs: any(pairs) },
    )
    // the index has nothing shorter than three letters, and folds case in fewer scripts
    const terms = matches.length === 0 ? [said] : words
    if (hits.length > 0 || terms.length === 0) return hits
    return this.#best(`SELECT * FROM (SELECT id, -lyntai_held(headline || char(10) || content, @terms) AS score
      FROM lyntai_memory_node WHERE engine = @engine AND task_key = @taskKey) WHERE score < 0`, latest,
    { ...where, terms: terms.map((t) => t.toUpperCase()).join('\n') })
  }

  /** The best of each grade among the entries a statement finds, each with a score, the lowest first; or among them all. */
  #best(found: string | undefined, order: string, values: Row): Row[] {
    const from = found ? 'f.score FROM found f CROSS JOIN lyntai_memory_node n ON n.id = f.id' : '0 AS score FROM lyntai_memory_node n'
    // first which, and only then what is told of them, since that takes a look at every tie
    const of = (grade: string) => `SELECT * FROM (SELECT n.id, ${from} WHERE ${inTask} AND n.grade ${grade} 2 ORDER BY score, ${order} LIMIT @limit)`
    return this.#all(`WITH ${found ? `found AS MATERIALIZED (${found}), ` : ''}page AS (${of('=')} UNION ALL ${of('<>')})
      ${select('page JOIN lyntai_memory_node n ON n.id = page.id', ', page.score')} ORDER BY page.score, ${order}`, values)
  }

  /** What the entries are tied to in their task, one tie of each kind to each neighbour, the strongest first. */
  neighbours(ids: number[], taskKey: string, limits: { kinds?: string[]; without?: string[]; perKind: number; total: number }): Neighbour[] {
    return this.#all(`SELECT ${columns}, x.from_id, x.kind, x.weight, p.position - x.strengthened_position AS tie_age
      FROM (SELECT *, ROW_NUMBER() OVER (PARTITION BY kind ORDER BY weight DESC, to_id DESC) AS kind_place
            FROM (SELECT e.*, ROW_NUMBER() OVER (PARTITION BY e.to_id, e.kind ORDER BY e.weight DESC, e.from_id DESC) AS pair_place
                  FROM lyntai_memory_edge e CROSS JOIN lyntai_memory_node t ON t.id = e.to_id
                  WHERE e.from_id IN (SELECT value FROM json_each(@ids)) AND e.to_id NOT IN (SELECT value FROM json_each(@ids))
                    AND t.engine = @engine AND t.task_key = @taskKey
                    AND (@kinds IS NULL OR e.kind IN (SELECT value FROM json_each(@kinds)))
                    AND e.kind NOT IN (SELECT value FROM json_each(@without)))
            WHERE pair_place = 1) x
      JOIN lyntai_memory_node n ON n.id = x.to_id JOIN lyntai_memory_position p ON p.engine = n.engine
      WHERE x.kind_place <= @perKind ORDER BY x.weight DESC, n.id DESC, x.kind LIMIT @total`, {
      ids: JSON.stringify(ids),
      taskKey,
      kinds: limits.kinds && JSON.stringify(limits.kinds),
      without: JSON.stringify(limits.without ?? []),
      perKind: limits.perKind,
      total: limits.total,
    }).map((row) => ({ ...nodeOf(row), from: row.from_id, kind: row.kind, weight: row.weight, tieAge: row.tie_age }))
  }

  /** The ties among these entries, but for the kinds left out. */
  among(ids: number[], without: string[]): { from: number; to: number; kind: string }[] {
    return this.#all(`SELECT from_id AS "from", to_id AS "to", kind FROM lyntai_memory_edge
      WHERE from_id IN (SELECT value FROM json_each(@ids)) AND to_id IN (SELECT value FROM json_each(@ids))
        AND kind NOT IN (SELECT value FROM json_each(@without)) ORDER BY from_id, to_id, kind`,
    { ids: JSON.stringify(ids), without: JSON.stringify(without) }) as { from: number; to: number; kind: string }[]
  }

  /** The entry written before this one: in the same scope, or anywhere in the task with the same value under a metadata key. */
  before(id: number, taskKey: string, by: { scope: string } | { key: string; value: string }): number | undefined {
    const same = 'scope' in by ? '' : 'JOIN lyntai_memory_node_meta m ON m.node_id = n.id AND m.key = @key AND m.value = @value'
    return this.#get(`SELECT MAX(n.id) AS id FROM lyntai_memory_node n ${same} WHERE ${inTask} AND n.id < @id`, { id, taskKey, ...by })?.id ?? undefined
  }

  tie({ from, to, kind, weight = 1, connects = true, adds = false }: Tie): void {
    this.#run(`INSERT INTO lyntai_memory_edge (from_id, to_id, kind, weight, strengthened_position, connects)
      VALUES (@from, @to, @kind, @weight, ${position}, @connects)
      ON CONFLICT (from_id, to_id, kind) DO UPDATE SET weight = weight + @weight * @adds,
        strengthened_position = excluded.strengthened_position, connects = excluded.connects`,
    { from, to, kind, weight, connects: Number(connects), adds: Number(adds) })
  }

  /** Makes an entry fresh again. */
  touch(id: number): void {
    this.#run(`UPDATE lyntai_memory_node SET last_recalled_position = ${position} WHERE id = @id AND engine = @engine`, { id })
  }

  supersede(id: number, by: number, at: Date): void {
    this.#run(`UPDATE lyntai_memory_node SET superseded_by = @by, superseded_at = @at, revision = revision + 1
      WHERE id = @id AND engine = @engine`, { id, by, at: timeText(at) })
  }

  /** False when it had been ended before, which then stands. */
  end(id: number, reason: string, at: Date): boolean {
    return this.#run(`UPDATE lyntai_memory_node SET ended_reason = @reason, revision = revision + 1,
        valid_to = CASE WHEN valid_to IS NULL OR valid_to > @at THEN @at ELSE valid_to END
      WHERE id = @id AND engine = @engine AND ended_reason IS NULL`, { id, reason, at: timeText(at) }) > 0
  }

  /** Deletes a scope, or a whole task, and takes the words out of the index as well. */
  forget(taskKey: string, scope: string | undefined): number {
    const removed = this.#run(`DELETE FROM lyntai_memory_node AS n WHERE ${inTask}`, { taskKey, scope })
    for (const index of removed > 0 ? ['lyntai_memory_node_fts', 'lyntai_memory_node_pairs'] : []) {
      this.#run(`INSERT INTO ${index}(${index}) VALUES ('optimize')`, {})
    }
    return removed
  }

  /** Deletes what is older than so many of its own stabilities, or was last written before a date. */
  prune(taskKey: string, scope: string | undefined, pastAge: number, before: Date | undefined): number {
    return this.#run(`DELETE FROM lyntai_memory_node AS n WHERE ${inTask} AND n.grade <> 2
        AND n.superseded_at IS NULL AND n.valid_to IS NULL AND n.ended_reason IS NULL
        AND ((${position} - n.last_recalled_position) / n.stability > @pastAge OR COALESCE(n.written_at, n.created_at) < @before)`,
    { taskKey, scope, pastAge, before: timeText(before) })
  }

  counts(taskKey: string, scope: string | undefined): { links: number; subjects: number } {
    return this.#get(`SELECT (SELECT COUNT(*) FROM lyntai_memory_edge e JOIN lyntai_memory_node n ON n.id = e.from_id WHERE ${inTask}) AS links,
      (SELECT COUNT(DISTINCT n.subject) FROM lyntai_memory_subject n WHERE ${inTask}) AS subjects`, { taskKey, scope }) as { links: number; subjects: number }
  }

  keepVector(id: number, model: string, vector: Float32Array, salience?: number): void {
    // from the entry, which may have been forgotten while the model was at work
    this.#run(`INSERT OR REPLACE INTO lyntai_memory_vector (node_id, model, vector)
      SELECT id, @model, @vector FROM lyntai_memory_node WHERE id = @id AND engine = @engine`,
    { id, model, vector: new Uint8Array(vector.buffer, vector.byteOffset, vector.byteLength) })
    if (salience !== undefined) this.#run('UPDATE lyntai_memory_node SET salience = @salience WHERE id = @id', { id, salience })
  }

  /** The entries nearest in meaning, the nearest first, each with its cosine. */
  nearest(vector: Float32Array, model: string, taskKey: string, scope: string | undefined, limit: number): { id: number; score: number }[] {
    const cosine = cosineTo(vector)
    const rows = this.#prepare(`SELECT v.node_id AS id, v.vector FROM lyntai_memory_vector v JOIN lyntai_memory_node n ON n.id = v.node_id
      WHERE ${inTask} AND v.model = @model`).iterate(this.#bound({ taskKey, scope, model }))
    return Array.from(rows, (row) => ({ id: row.id as number, score: cosine(row.vector as Uint8Array) }))
      .sort((a, b) => b.score - a.score || b.id - a.id)
      .slice(0, limit)
  }

  /** The next entries without a vector of this model. */
  unembedded(model: string, taskKey: string | undefined, after: number, limit: number): { id: number; content: string }[] {
    return this.#all(`SELECT n.id, n.content FROM lyntai_memory_node n LEFT JOIN lyntai_memory_vector v ON v.node_id = n.id AND v.model = @model
      WHERE n.engine = @engine AND (@taskKey IS NULL OR n.task_key = @taskKey) AND v.node_id IS NULL AND n.id > @after
      ORDER BY n.id LIMIT @limit`, { model, taskKey, after, limit }) as { id: number; content: string }[]
  }

  keepSubjects(id: number, subjects: string[]): void {
    this.#run('DELETE FROM lyntai_memory_subject WHERE engine = @engine AND node_id = @id', { id })
    this.#run(`INSERT INTO lyntai_memory_subject (engine, node_id, task_key, scope, subject)
      SELECT n.engine, n.id, n.task_key, n.scope, s.value FROM lyntai_memory_node n, json_each(@subjects) s WHERE n.id = @id`,
    { id, subjects: JSON.stringify(subjects) })
  }

  /** The subjects in use, the most used first. */
  subjects(taskKey: string, scope: string | undefined, limit: number): string[] {
    return this.#all(`SELECT n.subject FROM lyntai_memory_subject n WHERE ${inTask}
      GROUP BY n.subject ORDER BY COUNT(*) DESC, n.subject LIMIT @limit`, { taskKey, scope, limit }).map((row) => row.subject)
  }

  /** The entries about a subject, the newest first. */
  about(subject: string, taskKey: string, scope: string | undefined, limit: number): number[] {
    return this.#all(`SELECT n.node_id FROM lyntai_memory_subject n WHERE ${inTask} AND n.subject = @subject
      ORDER BY n.node_id DESC LIMIT @limit`, { subject, taskKey, scope, limit }).map((row) => row.node_id)
  }

  #all(sql: string, values: Row): Row[] {
    return this.#prepare(sql).all(this.#bound(values))
  }

  #get(sql: string, values: Row): Row | undefined {
    return this.#prepare(sql).get(this.#bound(values))
  }

  #run(sql: string, values: Row): number {
    return Number(this.#prepare(sql).run(this.#bound(values)).changes)
  }

  #prepare(sql: string): StatementSync {
    let statement = this.#statements.get(sql)
    if (!statement) {
      statement = this.#db.prepare(sql)
      statement.setAllowUnknownNamedParameters(true)
      this.#statements.set(sql, statement)
    }
    return statement
  }

  #bound(values: Row): Record<string, SQLInputValue> {
    return Object.fromEntries(Object.entries({ ...values, engine: this.#engine }).map(([name, value]) => [name, value ?? null]))
  }
}

const select = (from = 'lyntai_memory_node n', more = ''): string =>
  `SELECT ${columns}${more} FROM ${from} JOIN lyntai_memory_position p ON p.engine = n.engine`

const sha256 = (text: string): string => createHash('sha256').update(text).digest('hex')

const hashOf = ({ content, occurrence }: Identity): string =>
  occurrence === undefined ? sha256(content) : `${sha256(content)}:${sha256(occurrence)}`

function cosineTo(query: Float32Array): (stored: Uint8Array) => number {
  const length = Math.sqrt(query.reduce((sum, x) => sum + x * x, 0))
  return (stored) => {
    if (stored.byteLength !== query.byteLength) return 0
    const vector = new Float32Array(stored.buffer, stored.byteOffset, query.length)
    let dot = 0
    let squared = 0
    // one plain loop: this runs over every vector of a task, on the caller's thread
    for (let i = 0; i < query.length; i++) {
      const x = vector[i]!
      dot += query[i]! * x
      squared += x * x
    }
    return dot / (length * Math.sqrt(squared)) || 0
  }
}

function seedsOf(rows: Row[]): Seed[] {
  const matches = rows.filter((row) => row.matched !== 0).length
  let place = 0
  return rows.map((row) => {
    const matched = row.matched !== 0
    return { ...nodeOf(row), matched, relevance: matched ? 1 - place++ / matches : 0, wordWeight: matched ? -row.score : 0 }
  })
}

function nodeOf(row: Row): Node {
  return {
    id: row.id,
    taskKey: row.task_key,
    scope: row.scope,
    headline: row.headline,
    content: row.content,
    occurrence: row.occurrence ?? undefined,
    grade: row.grade === 2 ? 'authoritative' : 'associative',
    metadata: row.metadata ? JSON.parse(row.metadata) : undefined,
    stability: row.stability,
    salience: row.salience,
    age: row.age,
    degree: row.degree,
    strength: row.strength,
    strengthAge: row.strength_age,
    validity: validityOf(row),
    revision: row.revision,
  }
}

function validityOf(row: Row): Validity | undefined {
  const [from, to, supersededAt] = [timeOf(row.valid_from), timeOf(row.valid_to), timeOf(row.superseded_at)]
  if (!from && !to && !supersededAt) return undefined
  return {
    from,
    end: to && supersededAt ? (to < supersededAt ? to : supersededAt) : (to ?? supersededAt),
    supersededBy: row.superseded_by ?? undefined,
    endedReason: row.ended_reason ?? undefined,
  }
}

// written as the .NET library writes them, so the two kinds sort together: '2026-01-31 09:30:00.25+00:00'
const timeText = (time: Date | undefined): string | undefined =>
  time?.toISOString().replace('T', ' ').replace(/\.?0*Z$/, '+00:00')

const timeOf = (text: string | null): Date | undefined =>
  text === null ? undefined : new Date(text.replace(' ', 'T').replace(/(\+00:00)?$/, 'Z'))

const metadataText = (metadata: Record<string, string> | undefined): string | undefined =>
  metadata && Object.keys(metadata).length > 0
    ? JSON.stringify(Object.fromEntries(Object.entries(metadata).sort(([a], [b]) => (a < b ? -1 : 1))))
    : undefined
