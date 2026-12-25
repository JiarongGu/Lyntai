// Scripts written without spaces have no words to split a text at, so it is cut into overlapping pieces.
const spaceless = [
  /[\u3040-\u30ff]/, // kana
  /[\uac00-\ud7af]/, // hangul
  /[\u0e00-\u0e7f]/, // thai
  /[\u0e80-\u0eff]/, // lao
  /[\u1780-\u17ff]/, // khmer
  /[\u1000-\u109f]/, // myanmar
  /[\u0f00-\u0fff]/, // tibetan
  /[\u3400-\u4dbf\u4e00-\u9fff\uf900-\ufaff]/, // han
]
const letter = `[[${spaceless.map((s) => s.source.slice(1, -1)).join('')}]&&[\\p{L}\\p{M}]]`
const paired = new RegExp(letter, 'v')
const stretch = new RegExp(`[${letter}\\p{N}]+`, 'gv')
const maxTerms = 256

/** The words a trigram index can be asked for: those of three characters or more, and numbers among spaceless text. */
export function wordsIn(query: string): string[] {
  const words = tokens(query).flatMap((token) => [...runs(token)])
    .flatMap((run) => (run.spaceless ? run.text.match(/\p{N}{3,}/gu) ?? [] : trimmed(run.text)))
  return distinct(words)
}

/**
 * Every two characters that stand side by side in spaceless text. Most words of Chinese are two characters long, so the rare
 * ones among them say what a question is about.
 */
export function pairsIn(text: string): string[] {
  const pairs = new Set<string>()
  for (const [part] of text.matchAll(stretch)) {
    const characters = [...part]
    for (let i = 1; i < characters.length; i++) {
      const pair = characters[i - 1]! + characters[i]!
      if (paired.test(pair)) pairs.add(pair)
    }
  }
  return [...pairs]
}

/** All a text is compared with a query by: its words, and pieces of three and of two characters of spaceless text. */
export function termsIn(query: string): string[] {
  const pieces = (length: number, words: boolean) => distinct(tokens(query).flatMap((token) => [...runs(token)])
    .flatMap((run) => (run.spaceless ? overlapping(run.text, length) : words ? trimmed(run.text) : [])))
  return [...new Set([...pieces(3, true), ...pieces(2, false)])].slice(0, maxTerms)
}

/** Whether a text begins in a script written without spaces. */
export const startsSpaceless = (text: string): boolean => runs(text).next().value!.spaceless

const tokens = (query: string): string[] => query.replaceAll('\0', ' ').split(/\s+/)

const trimmed = (run: string): string[] => {
  const word = run.replace(/^\p{P}+|\p{P}+$/gu, '')
  return [...word].length >= 3 ? [word] : []
}

function overlapping(run: string, length: number): string[] {
  const characters = [...run].slice(0, maxTerms + length)
  return Array.from({ length: Math.max(0, characters.length - length + 1) }, (_, i) => characters.slice(i, i + length).join(''))
}

/** Each term once, whatever its case. */
function distinct(terms: string[]): string[] {
  const first = new Map<string, string>()
  for (const term of terms) if (!first.has(term.toUpperCase())) first.set(term.toUpperCase(), term)
  return [...first.values()].slice(0, maxTerms)
}

/** Cuts a token where the script changes. Digits and punctuation stay in the run they stand in. */
function* runs(token: string): Generator<{ text: string; spaceless: boolean }> {
  let start = 0
  let current: number | undefined
  for (let i = 0; i < token.length; i++) {
    const script = scriptOf(token[i]!)
    if (script === undefined || script === current) continue
    if (current !== undefined) {
      yield { text: token.slice(start, i), spaceless: current >= 0 }
      start = i
    }
    current = script
  }
  yield { text: token.slice(start), spaceless: current !== undefined && current >= 0 }
}

/** The place in `spaceless`, -1 for a letter of any other script, undefined for what is not a letter. */
function scriptOf(character: string): number | undefined {
  const script = spaceless.findIndex((s) => s.test(character))
  return script >= 0 || /\p{L}/u.test(character) ? script : undefined
}
