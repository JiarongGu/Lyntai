// Scripts written without spaces have no words to split a query at, so a run of one is cut into overlapping pieces.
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
const maxTerms = 256

/** What a trigram index can be asked for: words of three characters or more, and pieces of three. */
export const indexTerms = (query: string): string[] => collect(query, 3, true)

/** What a scan can be asked for: the same, and pieces of two, since two characters are a whole word in Chinese. */
export const substringTerms = (query: string): string[] =>
  [...new Set([...indexTerms(query), ...collect(query, 2, false)])].slice(0, maxTerms)

/** Whether a text begins in a script written without spaces. */
export const startsSpaceless = (text: string): boolean => runs(text).next().value!.spaceless

function collect(query: string, piece: number, words: boolean): string[] {
  const terms = new Map<string, string>()
  const add = (term: string) => { if (!terms.has(term.toUpperCase())) terms.set(term.toUpperCase(), term) }
  for (const token of query.replaceAll('\0', ' ').split(/\s+/)) {
    for (const run of runs(token)) {
      if (run.spaceless) {
        const characters = [...run.text]
        for (let i = 0; i + piece <= characters.length && terms.size < maxTerms; i++) add(characters.slice(i, i + piece).join(''))
      } else if (words) {
        const word = run.text.replace(/^\p{P}+|\p{P}+$/gu, '')
        if ([...word].length >= 3) add(word)
      }
    }
    if (terms.size >= maxTerms) break
  }
  return [...terms.values()].slice(0, maxTerms)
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
