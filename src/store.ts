import { createHash } from 'node:crypto'
import { DatabaseSync, type SQLInputValue, type StatementSync } from 'node:sqlite'
import type { Tick } from './decay.ts'
import { indexTerms, substringTerms } from './search-terms.ts'
import type { Grade, Validity } from './types.ts'

// The tables, columns and indexes are those of Lyntai for .NET, less what is not used here, so a file it wrote opens as it is.
const schema = `
CREATE TABLE IF NOT EXISTS lyntai_memory_position (engine TEXT PRIMARY KEY, position REAL NOT NULL);
CREATE TABLE IF NOT EXISTS lyntai_memory_node (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  engine TEXT NOT NULL,
  task_key TEXT NOT NULL,
  scope TEXT NOT NULL,
  headline TEXT NOT NULL,
  content TEXT NOT NULL,
  content_hash TEXT NOT NULL,
  grade INTEGER NOT NULL,
  metadata TEXT NULL,
  created_at TEXT NOT NULL,
  last_recalled_position REAL NOT NULL,
  stability REAL NOT NULL,
  salience REAL NOT NULL DEFAULT 1,
  valid_from TEXT NULL,
  valid_to TEXT NULL,
  superseded_by INTEGER NULL,
  superseded_at TEXT NULL,
  ended_reason TEXT NULL,
  revision INTEGER NOT NULL DEFAULT 0
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_lyntai_memory_node_dedup ON lyntai_memory_node(engine, task_key, scope, content_hash);
CREATE TABLE IF NOT EXISTS lyntai_memory_edge (
  from_id INTEGER NOT NULL REFERENCES lyntai_memory_node(id) ON DELETE CASCADE,
  to_id INTEGER NOT NULL REFERENCES lyntai_memory_node(id) ON DELETE CASCADE,
  kind TEXT NOT NULL DEFAULT '',
  weight REAL NOT NULL,
  strengthened_position REAL NOT NULL,
  connects INTEGER NOT NULL DEFAULT 1,
  PRIMARY KEY (from_id, to_id, kind)
);
CREATE INDEX IF NOT EXISTS ix_lyntai_memory_edge_to ON lyntai_memory_edge(to_id);
CREATE VIRTUAL TABLE IF NOT EXISTS lyntai_memory_node_fts USING fts5(
  headline, content, content='lyntai_memory_node', content_rowid='id', tokenize='trigram');
CREATE TRIGGER IF NOT EXISTS lyntai_memory_node_ai AFTER INSERT ON lyntai_memory_node BEGIN
  INSERT INTO lyntai_memory_node_fts(rowid, headline, content) VALUES (new.id, new.headline, new.content);
END;
CREATE TRIGGER IF NOT EXISTS lyntai_memory_node_ad AFTER DELETE ON lyntai_memory_node BEGIN
  INSERT INTO lyntai_memory_node_fts(lyntai_memory_node_fts, rowid, headline, content)
  VALUES ('delete', old.id, old.headline, old.content);
END;
CREATE TRIGGER IF NOT EXISTS lyntai_memory_node_au AFTER UPDATE OF headline, content ON lyntai_memory_node BEGIN
  INSERT INTO lyntai_memory_node_fts(lyntai_memory_node_fts, rowid, headline, content)
  VALUES ('delete', old.id, old.headline, old.content);
  INSERT INTO lyntai_memory_node_fts(rowid, headline, content) VALUES (new.id, new.headline, new.content);
END;`

const ties = 'FROM lyntai_memory_edge e WHERE e.from_id = n.id AND e.connects = 1'
const columns = `n.id, n.task_key, n.scope, n.headline, n.content, n.grade, n.metadata, n.stability, n.salience,
  n.valid_from, n.valid_to, n.superseded_by, n.superseded_at, n.ended_reason, n.revision,
  p.position - n.last_recalled_position AS age,
  (SELECT COUNT(*) ${ties}) AS degree,
  (SELECT COALESCE(SUM(e.weight), 0) ${ties}) AS strength,
  (SELECT COALESCE(p.position - MAX(e.strengthened_position), 0) ${ties}) AS strength_age`
const inTask = 'n.engine = @engine AND n.task_key = @taskKey AND (@scope IS NULL OR n.scope = @scope)'
const latest = 'n.salience DESC, n.last_recalled_position DESC, n.id DESC'

const grades: Record<Grade, number> = { associative: 1, authoritative: 2 }

export interface Node {
  id: number
  taskKey: string
  scope: string
  headline: string
  content: string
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
  /** False for an authoritative entry that came without matching. */
  matched: boolean
}

export interface Neighbour extends Node {
  from: number
  kind: string
  weight: number
  tieAge: number
}

export interface NodeWrite {
  taskKey: string
  scope: string
  content: string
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
  /** Whether it counts among the ties that keep an entry remembered. */
  connects: boolean
  /** Whether writing it again adds to its weight. */
  adds: boolean
}

type Row = Record<string, any>

export class Store {
  readonly #db: DatabaseSync
  readonly #engine: string
  readonly #statements = new Map<string, StatementSync>()

  constructor(path: string, engine: string) {
    this.#engine = engine
    this.#db = new DatabaseSync(path, { timeout: 5000 })
    try {
      const held = this.#db.prepare(`SELECT name FROM pragma_table_info('lyntai_memory_node')`).all().map((c) => c.name)
      if (held.length > 0 && !held.includes('revision')) {
        throw new Error(`${path} was written by Lyntai for .NET 3.5.3 or earlier, which does not open as it is; nothing was changed`)
      }
      this.#db.exec(`PRAGMA journal_mode = WAL; PRAGMA foreign_keys = ON; ${schema}`)
      // LIKE ignores case for ASCII letters alone
      this.#db.function('lyntai_fold', { deterministic: true }, (text) => (typeof text === 'string' ? text.toUpperCase() : text))
    } catch (error) {
      this.#db.close()
      throw error
    }
  }

  close(): void {
    this.#db.close()
  }

  /** Runs `work` whole or not at all. */
  transaction<T>(work: () => T): T {
    this.#db.exec('BEGIN IMMEDIATE')
    try {
      const result = work()
      this.#db.exec('COMMIT')
      return result
    } catch (error) {
      if (this.#db.isTransaction) this.#db.exec('ROLLBACK')
      throw error
    }
  }

  /** Stores an entry, or refreshes the one in the same words: what the write states replaces, what it leaves out stays. */
  upsert(write: NodeWrite): number {
    this.#run(`INSERT INTO lyntai_memory_position (engine, position) VALUES (@engine, @advance)
      ON CONFLICT (engine) DO UPDATE SET position = position + @advance`, { advance: write.tick.advance })
    // an entry that was ended keeps the time it held: saying it again does not make it true again
    const validFrom = 'CASE WHEN ended_reason IS NULL THEN COALESCE(@validFrom, valid_from, @validFromIfUnset) ELSE valid_from END'
    const validTo = 'CASE WHEN ended_reason IS NULL THEN COALESCE(@validTo, valid_to) ELSE valid_to END'
    return this.#get(`INSERT INTO lyntai_memory_node (engine, task_key, scope, headline, content, content_hash, grade, metadata,
        created_at, last_recalled_position, stability, valid_from, valid_to)
      VALUES (@engine, @taskKey, @scope, COALESCE(@headline, @derivedHeadline), @content, @hash, COALESCE(@grade, 1), @metadata,
        @now, (SELECT position FROM lyntai_memory_position WHERE engine = @engine), @stability,
        COALESCE(@validFrom, @validFromIfUnset), @validTo)
      ON CONFLICT (engine, task_key, scope, content_hash) DO UPDATE SET
        last_recalled_position = excluded.last_recalled_position,
        headline = COALESCE(@headline, headline),
        grade = COALESCE(@grade, grade),
        metadata = COALESCE(@metadata, metadata),
        valid_from = ${validFrom},
        valid_to = ${validTo},
        revision = revision + (COALESCE(@headline, headline) IS NOT headline OR COALESCE(@grade, grade) IS NOT grade
          OR COALESCE(@metadata, metadata) IS NOT metadata OR ${validFrom} IS NOT valid_from OR ${validTo} IS NOT valid_to)
      RETURNING id`, {
      taskKey: write.taskKey,
      scope: write.scope,
      headline: write.headline,
      derivedHeadline: write.derivedHeadline,
      content: write.content,
      hash: createHash('sha256').update(write.content).digest('hex'),
      grade: write.grade && grades[write.grade],
      metadata: metadataText(write.metadata),
      now: timeText(write.now),
      stability: write.tick.stability,
      validFrom: timeText(write.validFrom),
      validFromIfUnset: timeText(write.validFromIfUnset),
      validTo: timeText(write.validTo),
    })!.id
  }

  node(id: number): Node | undefined {
    const row = this.#get(`${select()} WHERE n.id = @id AND n.engine = @engine`, { id })
    return row && nodeOf(row)
  }

  /** What the query matches, best first, with every authoritative entry ahead; what was used last when there is no query. */
  seed(taskKey: string, scope: string | undefined, query: string | undefined, limit: number): Seed[] {
    const where = { taskKey, scope, limit }
    if (!query?.trim()) {
      return seedsOf(this.#all(`${select()} WHERE ${inTask} ORDER BY (n.grade = 2) DESC, ${latest} LIMIT @limit`, where))
    }
    const terms = indexTerms(query)
    if (terms.length > 0) {
      const hits = this.#all(`${select('lyntai_memory_node_fts JOIN lyntai_memory_node n ON n.id = lyntai_memory_node_fts.rowid')}
        WHERE lyntai_memory_node_fts MATCH @match AND ${inTask}
        ORDER BY (n.grade = 2) DESC, bm25(lyntai_memory_node_fts), n.salience DESC, n.id DESC LIMIT @limit`,
      { ...where, match: terms.map((t) => `"${t.replaceAll('"', '""')}"`).join(' OR ') })
      if (hits.length > 0) {
        const found = new Set(hits.map((h) => h.id))
        const unmatched = this.#all(`${select()} WHERE ${inTask} AND n.grade = 2 ORDER BY ${latest} LIMIT @limit`, where)
          .filter((row) => !found.has(row.id))
          .map((row) => ({ ...row, matched: 0 }))
        const exact = hits.filter((h) => h.grade === 2)
        return seedsOf([...exact, ...unmatched, ...hits.slice(exact.length)].slice(0, limit))
      }
    }
    const shorter = substringTerms(query)
    if (shorter.length === 0) shorter.push(query.trim())
    const holds = shorter.map((_, i) => `(lyntai_fold(n.content) LIKE @like${i} ESCAPE '\\' OR lyntai_fold(n.headline) LIKE @like${i} ESCAPE '\\')`)
    return seedsOf(this.#all(`${select(undefined, `, (${holds.join(' OR ')}) AS matched`)}
      WHERE ${inTask} AND (n.grade = 2 OR ${holds.join(' OR ')})
      ORDER BY (n.grade = 2) DESC, ${holds.join(' + ')} DESC, ${latest} LIMIT @limit`, {
      ...where,
      ...Object.fromEntries(shorter.map((term, i) => [`like${i}`, `%${term.toUpperCase().replace(/[\\%_]/g, '\\$&')}%`])),
    }))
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

  /** The entry written before this one in the same scope. */
  before(id: number, taskKey: string, scope: string): number | undefined {
    return this.#get(`SELECT MAX(n.id) AS id FROM lyntai_memory_node n WHERE ${inTask} AND n.id < @id`, { id, taskKey, scope })?.id ?? undefined
  }

  tie({ from, to, kind, connects, adds }: Tie): void {
    this.#run(`INSERT INTO lyntai_memory_edge (from_id, to_id, kind, weight, strengthened_position, connects)
      VALUES (@from, @to, @kind, 1, (SELECT position FROM lyntai_memory_position WHERE engine = @engine), @connects)
      ON CONFLICT (from_id, to_id, kind) DO UPDATE SET weight = weight + @adds,
        strengthened_position = excluded.strengthened_position, connects = excluded.connects`,
    { from, to, kind, connects: Number(connects), adds: Number(adds) })
  }

  /** Makes an entry fresh again. */
  touch(id: number): void {
    this.#run(`UPDATE lyntai_memory_node SET last_recalled_position = (SELECT position FROM lyntai_memory_position WHERE engine = @engine)
      WHERE id = @id AND engine = @engine`, { id })
  }

  supersede(id: number, by: number, at: Date): void {
    this.#run(`UPDATE lyntai_memory_node SET superseded_by = @by, superseded_at = @at, revision = revision + 1
      WHERE id = @id AND engine = @engine`, { id, by, at: timeText(at) })
  }

  #all(sql: string, values: Row): Row[] {
    return this.#prepare(sql).all(this.#bound(values))
  }

  #get(sql: string, values: Row): Row | undefined {
    return this.#prepare(sql).get(this.#bound(values))
  }

  #run(sql: string, values: Row): void {
    this.#prepare(sql).run(this.#bound(values))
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

function seedsOf(rows: Row[]): Seed[] {
  const matches = rows.filter((row) => row.matched !== 0).length
  let place = 0
  return rows.map((row) => {
    const matched = row.matched !== 0
    return { ...nodeOf(row), matched, relevance: matched ? 1 - place++ / matches : 0 }
  })
}

function nodeOf(row: Row): Node {
  return {
    id: row.id,
    taskKey: row.task_key,
    scope: row.scope,
    headline: row.headline,
    content: row.content,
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
