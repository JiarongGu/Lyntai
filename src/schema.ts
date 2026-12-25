import { DatabaseSync } from 'node:sqlite'
import { pairsIn } from './search-terms.ts'

// The tables, columns and indexes are those of Lyntai for .NET, less what is not used here, so a file it wrote opens as it is.
// Two are our own: the vectors, kept with their entry so that nothing of an entry outlives it, and the index of pairs.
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
  occurrence TEXT NULL,
  grade INTEGER NOT NULL,
  metadata TEXT NULL,
  created_at TEXT NOT NULL,
  written_at TEXT NULL,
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

CREATE TABLE IF NOT EXISTS lyntai_memory_subject (
  engine TEXT NOT NULL,
  node_id INTEGER NOT NULL REFERENCES lyntai_memory_node(id) ON DELETE CASCADE,
  task_key TEXT NOT NULL,
  scope TEXT NOT NULL,
  subject TEXT NOT NULL,
  PRIMARY KEY (engine, node_id, subject)
);
CREATE INDEX IF NOT EXISTS ix_lyntai_memory_subject_lookup ON lyntai_memory_subject(engine, subject, task_key, scope, node_id DESC);
CREATE INDEX IF NOT EXISTS ix_lyntai_memory_subject_node ON lyntai_memory_subject(node_id);

CREATE TABLE IF NOT EXISTS lyntai_memory_vector (
  node_id INTEGER PRIMARY KEY REFERENCES lyntai_memory_node(id) ON DELETE CASCADE,
  model TEXT NOT NULL,
  vector BLOB NOT NULL
);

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
END;

CREATE VIRTUAL TABLE IF NOT EXISTS lyntai_memory_node_pairs USING fts5(
  pairs, content='', contentless_delete=1, tokenize="unicode61 remove_diacritics 0 categories 'L* M* N*'");
CREATE TRIGGER IF NOT EXISTS lyntai_memory_node_pairs_ad AFTER DELETE ON lyntai_memory_node BEGIN
  DELETE FROM lyntai_memory_node_pairs WHERE rowid = old.id;
END;
CREATE INDEX IF NOT EXISTS ix_lyntai_memory_node_authoritative ON lyntai_memory_node(engine, task_key) WHERE grade = 2;

CREATE TABLE IF NOT EXISTS lyntai_memory_node_meta (
  node_id INTEGER NOT NULL REFERENCES lyntai_memory_node(id) ON DELETE CASCADE,
  key TEXT NOT NULL,
  value TEXT NOT NULL,
  PRIMARY KEY (node_id, key)
);
CREATE INDEX IF NOT EXISTS ix_lyntai_memory_node_meta_kv ON lyntai_memory_node_meta(key, value, node_id);
CREATE TRIGGER IF NOT EXISTS lyntai_memory_node_meta_ai AFTER INSERT ON lyntai_memory_node WHEN new.metadata IS NOT NULL BEGIN
  INSERT INTO lyntai_memory_node_meta (node_id, key, value) SELECT new.id, j.key, j.value FROM json_each(new.metadata) j;
END;
CREATE TRIGGER IF NOT EXISTS lyntai_memory_node_meta_au AFTER UPDATE OF metadata ON lyntai_memory_node BEGIN
  DELETE FROM lyntai_memory_node_meta WHERE node_id = old.id;
  INSERT INTO lyntai_memory_node_meta (node_id, key, value) SELECT new.id, j.key, j.value FROM json_each(new.metadata) j;
END;`

export function openDatabase(path: string): DatabaseSync {
  const database = new DatabaseSync(path, { timeout: 5000 })
  try {
    const columns = () => database.prepare(`SELECT name FROM pragma_table_info('lyntai_memory_node')`).all().map((c) => c.name)
    const held = columns()
    if (held.length > 0 && !held.includes('occurrence')) {
      throw new Error(`${path} was written by Lyntai for .NET 3.5.3 or earlier, which does not open as it is; nothing was changed`)
    }
    // secure_delete, so that what is forgotten is overwritten and not only let go
    database.exec('PRAGMA foreign_keys = ON; PRAGMA secure_delete = ON')
    if (!held.includes('written_at')) {
      // whole and by one process, while others that open the file as well wait
      database.exec('BEGIN IMMEDIATE')
      const now = columns()
      if (now.length > 0 && !now.includes('written_at')) database.exec('ALTER TABLE lyntai_memory_node ADD COLUMN written_at TEXT NULL')
      database.exec(`${schema} COMMIT`)
    }
    database.exec('PRAGMA journal_mode = WAL')
    // how many of the terms, one to a line and in capitals, stand in a text
    database.function('lyntai_held', { deterministic: true }, (text, terms) => {
      const capitals = String(text).toUpperCase()
      return String(terms).split('\n').filter((term) => capitals.includes(term)).length
    })
    const unindexed = database.prepare('SELECT id FROM lyntai_memory_node WHERE id NOT IN (SELECT id FROM lyntai_memory_node_pairs_docsize)').all()
    if (unindexed.length > 0) {
      database.exec('BEGIN IMMEDIATE')
      for (const { id } of unindexed) indexPairs(database, id as number)
      database.exec('COMMIT')
    }
    return database
  } catch (error) {
    database.close()
    throw error
  }
}

/** Notes which pairs of spaceless characters an entry holds. SQL has no good way to say it, so no trigger can. */
export function indexPairs(database: DatabaseSync, id: number): void {
  const { headline, content } = database.prepare('SELECT headline, content FROM lyntai_memory_node WHERE id = ?').get(id)!
  database.prepare('INSERT OR REPLACE INTO lyntai_memory_node_pairs (rowid, pairs) VALUES (?, ?)').run(id, pairsIn(`${headline}\n${content}`).join(' '))
}
