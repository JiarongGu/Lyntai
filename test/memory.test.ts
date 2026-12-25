import assert from 'node:assert/strict'
import { mkdirSync, mkdtempSync, rmSync } from 'node:fs'
import { join } from 'node:path'
import { test, type TestContext } from 'node:test'
import { DatabaseSync } from 'node:sqlite'
import { openMemory, type MemoryRecall } from '../src/index.ts'

const day = 24 * 60 * 60 * 1000
const headlines = (recall: MemoryRecall) => recall.items.map((i) => i.headline)

/** A memory whose clock moves a minute with every reading, so that no two writes are a burst. */
function memoryOf(t: TestContext, path = ':memory:') {
  let at = Date.UTC(2026, 0, 1)
  const memory = openMemory(path, { now: () => new Date((at += 60_000)) })
  t.after(() => memory.close())
  return Object.assign(memory, { pass: (ms: number) => { at += ms } })
}

function folder(t: TestContext): string {
  const parent = join(import.meta.dirname, '../.tmp')
  mkdirSync(parent, { recursive: true })
  const path = mkdtempSync(join(parent, 'test-'))
  t.after(() => rmSync(path, { recursive: true }))
  return path
}

const people = { taskKey: 'me', scope: 'people' }

test('an entry is found by its own words, in scripts with and without spaces', async (t) => {
  const memory = memoryOf(t)
  for (const content of ['The deploy gate is the verify script.', '部署前要先跑测试', '配偶是爱丽丝', 'Reste à l’ÉCOLE jusqu’à midi']) {
    await memory.remember({ ...people, content })
  }
  const find = async (query: string) => headlines(await memory.recall({ taskKey: 'me', query, lens: 'lookup' }))
  assert.deepEqual(await find('what is the deploy gate?'), ['The deploy gate is the verify script.'])
  assert.deepEqual(await find('跑测试'), ['部署前要先跑测试'])
  assert.deepEqual(await find('配偶'), ['配偶是爱丽丝'], 'two characters are below what the index holds')
  assert.deepEqual(await find('École'), ['Reste à l’ÉCOLE jusqu’à midi'])
  assert.deepEqual(await find('zebra 斑马'), [])
})

test('wandering from an entry reaches what was written around it, though they share no word', async (t) => {
  const memory = memoryOf(t)
  const trip = await memory.remember({ ...people, content: 'We booked the ferry to Oslo.' })
  const tent = await memory.remember({ ...people, content: 'Mei lends us her tent.' })
  const rain = await memory.remember({ ...people, content: 'Rain is forecast all week.', links: [{ to: trip.id, kind: 'threatens' }] })

  const found = await memory.recall({ taskKey: 'me', query: 'ferry', lens: 'wander' })
  assert.deepEqual(found.items.map((i) => i.id), [trip.id])
  const near = await memory.expand(trip.id, { lens: 'wander' })
  assert.deepEqual(near.items.map((i) => [i.id, i.reach?.kind]), [[trip.id, undefined], [tent.id, 'precedes']])
  const far = await memory.expand(trip.id, { lens: 'wander', hops: 2 })
  assert.deepEqual(far.items[2]?.reach, { steps: 2, origin: trip.id, from: tent.id, kind: 'precedes', weight: 1 })
  assert.deepEqual((await memory.expand(rain.id, { kinds: ['threatens'] })).items.map((i) => i.id), [rain.id, trip.id])
})

test('entries found together are tied, and a later recall of one brings the other', async (t) => {
  const memory = memoryOf(t)
  await memory.remember({ ...people, content: 'The boiler was serviced by Anna.' })
  await memory.remember({ ...people, content: 'The boiler key hangs in the hall.' })
  const byName = () => memory.recall({ taskKey: 'me', query: 'Anna' })
  assert.equal((await memory.recall({ taskKey: 'me', query: 'Anna', lens: 'lookup' })).items.length, 1)
  await memory.recall({ taskKey: 'me', query: 'boiler' })
  const brought = (await byName()).items[1]
  assert.equal(brought?.headline, 'The boiler key hangs in the hall.')
  assert.equal(brought?.reach?.kind, 'recalled-with')
})

test('a corrected fact gives way to the new one and stays as history', async (t) => {
  const memory = memoryOf(t)
  const paris = await memory.remember({ ...people, content: 'The client lives in Paris.', validFrom: new Date('2025-01-01') })
  const berlin = await memory.remember({
    ...people, content: 'The client lives in Berlin.', validFrom: new Date('2025-06-01'), supersedes: [paris.id],
  })
  const read = async (validity?: 'history' | Date) => (await memory.recall({ taskKey: 'me', query: 'client lives', validity })).items
  assert.deepEqual((await read()).map((i) => i.id), [berlin.id])
  assert.deepEqual((await read(new Date('2025-03-01'))).map((i) => i.id), [paris.id])
  const old = (await read('history')).find((i) => i.id === paris.id)
  assert.deepEqual(old?.validity, {
    from: new Date('2025-01-01'), end: new Date('2025-06-01'), supersededBy: berlin.id, endedReason: undefined,
  })
  assert.equal((await memory.expand(paris.id)).items[0]?.content, 'The client lives in Paris.')
})

test('a refused correction leaves nothing behind', async (t) => {
  const memory = memoryOf(t)
  const one = await memory.remember({ ...people, content: 'The office closes at five.' })
  const two = await memory.remember({ ...people, content: 'The office closes at six.', supersedes: [one.id] })
  const count = async () => (await memory.recall({ taskKey: 'me', query: 'office', validity: 'history' })).items.length
  await assert.rejects(memory.remember({ ...people, content: 'The office closes at seven.', supersedes: [one.id] }), /already replaced by entry 2/)
  await assert.rejects(memory.remember({ ...people, content: 'The office closes at five.', supersedes: [two.id] }), /has ended/)
  await assert.rejects(memory.remember({ taskKey: 'other', scope: 'people', content: 'The office is gone.', supersedes: [two.id] }), /no entry 2/)
  assert.equal(await count(), 2)
  assert.deepEqual((await memory.recall({ taskKey: 'other' })).items, [])
})

test('the same words refresh one entry, and what the write leaves out stays', async (t) => {
  const memory = memoryOf(t)
  const first = await memory.remember({ ...people, content: 'The spare key is with Mei.', headline: 'spare key', metadata: { source: 'chat' }, grade: 'authoritative' })
  const again = await memory.remember({ ...people, content: 'The spare key is with Mei.' })
  assert.equal(again.id, first.id)
  const read = async () => (await memory.recall({ taskKey: 'me', query: 'spare' })).items[0]!
  const kept = await read()
  assert.deepEqual([kept.headline, kept.grade, kept.metadata, kept.revision], ['spare key', 'authoritative', { source: 'chat' }, 0])
  await memory.remember({ ...people, content: 'The spare key is with Mei.', metadata: { source: 'letter' } })
  const changed = await read()
  assert.deepEqual([changed.metadata, changed.revision], [{ source: 'letter' }, 1])
})

test('an unused entry fades as others are written, using it brings it back, and an authoritative one never fades', async (t) => {
  const memory = memoryOf(t)
  const { id } = await memory.remember({ ...people, content: 'The plumber is called Otto.' })
  const rule = await memory.remember({ ...people, content: 'Never deploy on a Friday.', grade: 'authoritative' })
  memory.pass(400 * day)
  const held = async (which: number) => (await memory.recall({ taskKey: 'me', limit: 100, lens: 'lookup' })).items.find((i) => i.id === which)!.retrievability
  assert.ok(await held(id) > 0.9, 'time alone buries nothing')
  for (let i = 0; i < 60; i++) await memory.remember({ taskKey: 'me', scope: 'log', content: `Entry number ${i} of the log.` })
  assert.ok(await held(id) < 0.5)
  await memory.recall({ taskKey: 'me', query: 'plumber' })
  assert.equal(await held(id), 1)
  assert.equal(await held(rule.id), 1)
  const page = (await memory.recall({ taskKey: 'me', query: 'log', limit: 3 })).items
  assert.deepEqual(page.at(-1)?.content, 'Never deploy on a Friday.', 'it keeps a place on every page')
  assert.equal(page.length, 3)
})

test('entries that ended do not crowd out one that holds', async (t) => {
  const memory = memoryOf(t)
  const holds = await memory.remember({ ...people, content: 'Status of the gate: a long note about how the gate is at last open and staying open.' })
  for (let i = 0; i < 30; i++) {
    await memory.remember({ ...people, content: `Status gate ${i}`, validFrom: new Date('2020-01-01'), validTo: new Date('2020-01-02') })
  }
  assert.deepEqual((await memory.recall({ taskKey: 'me', query: 'status gate', limit: 2 })).items.map((i) => i.id), [holds.id])
})

test('what was remembered is there after the file is closed and opened, for the engine that wrote it', async (t) => {
  const path = join(folder(t), 'memory.db')
  const before = openMemory(path)
  const paris = await before.remember({ ...people, content: 'The client lives in Paris.', metadata: { source: 'call' } })
  await before.remember({ ...people, content: 'The client lives in Berlin.', supersedes: [paris.id] })
  before.close()

  const after = openMemory(path)
  assert.deepEqual(headlines(await after.recall({ taskKey: 'me', query: 'client' })), ['The client lives in Berlin.'])
  const old = (await after.expand(paris.id)).items[0]
  assert.deepEqual([old?.metadata, old?.validity?.supersededBy], [{ source: 'call' }, 2])
  after.close()

  const other = openMemory(path, { engine: 'other' })
  assert.deepEqual((await other.recall({ taskKey: 'me', query: 'client' })).items, [])
  assert.deepEqual((await other.expand(paris.id)).items, [])
  other.close()
})

test('a file of an earlier shape is refused and left as it was', (t) => {
  const path = join(folder(t), 'earlier.db')
  const earlier = new DatabaseSync(path)
  earlier.exec('CREATE TABLE lyntai_memory_node (id INTEGER PRIMARY KEY, engine TEXT, content TEXT)')
  earlier.close()
  assert.throws(() => openMemory(path), /3\.5\.3 or earlier/)
  const still = new DatabaseSync(path)
  assert.deepEqual(still.prepare('SELECT name FROM sqlite_master').all().map((r) => r.name), ['lyntai_memory_node'])
  still.close()
})
