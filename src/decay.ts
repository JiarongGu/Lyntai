// Memory ages by what is written after it, not by the calendar: a position moves on with every write, and an entry's age is
// how far the position has moved since the entry was last written or used.

const initialStability = 20
const maxStability = 2000
const maxSalience = 4
const maxBoost = 4
const tieHalfLife = 100
const burstWindow = 5000

export interface DecayState {
  age: number
  /** The age at which retrievability is one half. */
  stability: number
  /** 1 for an ordinary entry; more for one unlike everything around it, which then fades that much slower. */
  salience: number
  /** The weight of its ties, and how long ago the last was made. A well-tied entry fades slower. */
  strength: number
  strengthAge: number
}

export function retrievability(state: DecayState): number {
  if (state.age <= 0) return 1
  const stability = state.stability > 0
    ? state.stability * Math.min(Math.max(state.salience, 1), maxSalience)
    : initialStability
  const boost = Math.min(1 + 0.5 * Math.log(1 + faded(state.strength, state.strengthAge)), maxBoost)
  const held = Math.max(stability, Math.min(stability * boost, maxStability))
  return (1 + (3 * state.age) / held) ** -0.5
}

/**
 * The age, counted in stabilities, past which an entry is below `floor` however well tied and unusual it is. What it rules
 * out is less than what is below the floor, since what it rules out is deleted.
 */
export const agePast = (floor: number): number =>
  floor > 0 ? ((floor ** -2 - 1) / 3) * maxBoost * maxSalience * (1 + 1e-9) : Infinity

/** How unusual an entry is, by how near the nearest of the others is. Nothing until there are three to compare it with. */
export function salienceOf(nearness: number[]): number | undefined {
  const novelty = Math.min(1 - (nearness[0] ?? 1), 1)
  return nearness.length >= 3 && novelty > 0 ? 1 + 1.5 * novelty : undefined
}

/** What a tie still weighs. */
export const faded = (weight: number, age: number): number => (age <= 0 ? weight : weight * 2 ** (-age / tieHalfLife))

export interface Tick {
  /** How far the write moves the position. */
  advance: number
  stability: number
}

/** The last write, and how many came in one burst up to it. */
export interface Burst {
  at: number
  writes: number
}

export const continued = (last: Burst | undefined, now: Date): Burst =>
  ({ at: now.getTime(), writes: last && now.getTime() - last.at <= burstWindow ? last.writes + 1 : 1 })

/**
 * Writes within five seconds of each other count for less and less, and are held less firmly: reading in a document neither
 * buries what was known before it, nor stays as long as a note written by itself.
 */
export const tickOf = ({ writes }: Burst): Tick => ({ advance: 1 / writes, stability: initialStability / Math.sqrt(writes) })
