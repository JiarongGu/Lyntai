import { substringTerms } from './search-terms.ts'
import type { Passage } from './types.ts'

const inWord = '[\\p{L}\\p{Nd}_]'
const mostHitsPerTerm = 64

interface Text {
  headline: string
  content: string
}

interface Term {
  text: string
  /** Matches the empty place before each occurrence, so that occurrences may overlap. */
  pattern: RegExp
  weight: number
}

/** How well the query's words are held by each of the texts, and where. Nothing when the query has no words to look for. */
export function matcherOf(query: string, texts: Text[]) {
  const names = identifiersIn(query)
  const folded = new Set(names.map((n) => n.toUpperCase()))
  const words = substringTerms(query).filter((t) => !folded.has(t.toUpperCase()))
  if (names.length + words.length === 0) return undefined

  const whole = new Map(texts.map((t) => [t, `${t.headline}\n${t.content}`]))
  const upper = new Map(texts.map((t) => [t, whole.get(t)!.toUpperCase()]))
  const termOf = (text: string, isName: boolean) => {
    const escaped = text.replace(/[\\^$.*+?()[\]{}|/]/g, '\\$&')
    const pattern = isName ? new RegExp(`(?<!${inWord})(?=${escaped}(?!${inWord}))`, 'gu') : new RegExp(`(?=${escaped})`, 'giu')
    const holders = new Set(texts.filter((t) => (isName ? whole.get(t)!.search(pattern) >= 0 : upper.get(t)!.includes(text.toUpperCase()))))
    const held = holders.size || texts.length
    return { text, pattern, holders, weight: Math.log(1 + (texts.length - held + 0.5) / (held + 0.5)) }
  }
  const terms = [...names.map((n) => termOf(n, true)), ...words.map((w) => termOf(w, false))]
  const total = terms.reduce((sum, t) => sum + t.weight, 0)

  return {
    /** The share of the query's words one of the texts holds, a word few of them hold counting for more. */
    score: (text: Text): number => Math.min(terms.reduce((sum, t) => sum + (t.holders.has(text) ? t.weight : 0), 0) / total, 1),
    passage: (content: string, length: number): Passage | undefined => passageOf(content, terms, length),
  }
}

/** Names such as D123, ISSUE-42, snake_case, innerCaps and README.md. They count only whole, and in the same case. */
function identifiersIn(query: string): string[] {
  const edges = new RegExp(`^(?:(?!${inWord}).)+|(?:(?!${inWord}).)+$`, 'gsu')
  const tokens = query.replaceAll('\0', ' ').split(/\s+/).map((token) => token.replace(edges, ''))
  return [...new Set(tokens.filter((t) => t.length > 1 && /\p{L}/u.test(t)
    && (/[\p{Nd}_]|\p{Ll}\p{Lu}/u.test(t) || /^[^.]{2,}\..{2,}$/s.test(t))))]
}

/** The stretch of the content that holds the most of the query's weight, with what room is left spent around it. */
function passageOf(content: string, terms: Term[], length: number): Passage | undefined {
  const hits = terms.flatMap((term) => [...content.matchAll(term.pattern)].slice(0, mostHitsPerTerm)
    .map(({ index }) => ({ start: index, end: index + term.text.length, term })))
    .sort((a, b) => a.start - b.start)
  if (hits.length === 0) return undefined

  const inside = new Map<Term, number>()
  let weight = 0
  let best = { weight: -1, from: 0, to: 0 }
  for (let from = 0, to = 0; from < hits.length; from++) {
    for (; to < hits.length && (to <= from || hits[to]!.end - hits[from]!.start <= length); to++) {
      const { term } = hits[to]!
      if (!inside.get(term)) weight += term.weight
      inside.set(term, (inside.get(term) ?? 0) + 1)
    }
    if (weight > best.weight) best = { weight, from, to }
    const { term } = hits[from]!
    inside.set(term, inside.get(term)! - 1)
    if (!inside.get(term)) weight -= term.weight
  }
  const matched = hits.slice(best.from, best.to)
  return cut(content, matched[0]!.start, Math.max(...matched.map((h) => h.end)), length)
}

/** Widens a match to `length`, a third of the room before it, and tidies the edges to a line or a word where one is near. */
function cut(content: string, matchStart: number, matchEnd: number, length: number): Passage {
  const room = Math.max(0, length - (matchEnd - matchStart))
  let start = Math.max(0, matchStart - Math.floor(room / 3))
  let end = Math.max(matchEnd, Math.min(content.length, start + length))
  start = Math.min(matchStart, Math.max(0, Math.min(start, end - length)))
  if (start > 0) {
    const line = content.slice(start, matchStart).lastIndexOf('\n')
    const space = content.slice(start, Math.min(start + 32, matchStart)).indexOf(' ')
    start += (line >= 0 ? line : space) + 1
  }
  if (end < content.length) {
    const floor = Math.max(matchEnd, end - 32)
    const space = content.slice(floor, end).lastIndexOf(' ')
    if (space >= 0) end = floor + space
  }
  if (start > 0 && isLowSurrogate(content, start)) start--
  if (end < content.length && isLowSurrogate(content, end)) end--
  return { text: content.slice(start, end), start, contentLength: content.length }
}

const isLowSurrogate = (text: string, at: number): boolean => (text.charCodeAt(at) & 0xfc00) === 0xdc00
