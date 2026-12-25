// Reciprocal rank fusion: each signal votes by the place it gives a candidate, never by its raw number, so no signal can
// drown another because of the scale it happens to have.

const k = 60

export interface Candidate {
  id: number
  relevance: number
  retrievability: number
  hop: number
  /** Its place in each channel that matched it; none when a tie brought it. */
  places: number[]
}

/** Best first. `ages` is whether being fresh, and being close to what matched, count too. */
export function rank<T extends Candidate>(candidates: T[], ages: boolean): T[] {
  const matched = candidates.some((c) => c.places.length > 0)
  const relevance = placesOf(candidates.map((c) => -c.relevance))
  const fresh = placesOf(candidates.map((c) => -c.retrievability))
  const near = placesOf(candidates.map((c) => c.hop))
  const vote = (place: number) => 1 / (k + place)
  return candidates
    .map((candidate, i) => {
      const found = matched ? candidate.places.reduce((sum, place) => sum + vote(place), 0) : vote(relevance[i]!)
      return { candidate, score: ages ? found + vote(fresh[i]!) + vote(near[i]!) : found }
    })
    .sort((a, b) => b.score - a.score || b.candidate.id - a.candidate.id)
    .map((scored) => scored.candidate)
}

/**
 * How many of `most` places go to authoritative entries: all they need, but never the half that others found can fill, nor the
 * only one when none of them was found itself.
 */
export const placesReserved = (authoritative: number, others: number, most: number, found = true): number =>
  Math.min(authoritative, most - Math.min(others, Math.max(Math.floor(most / 2), found ? 0 : 1)))

/** The place of each value, the lowest first. Equal values share a place, and the ones it would have filled stay empty. */
export function placesOf(values: number[]): number[] {
  const order = [...values].sort((a, b) => a - b)
  return values.map((value) => order.indexOf(value) + 1)
}
