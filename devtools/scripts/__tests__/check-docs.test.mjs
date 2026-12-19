// check-docs — the prose gate (retired vocabulary). See devtools/scripts/check-docs.mjs.
//
// The first three tests are REGRESSION tests for three measured defects, all found in one sitting on
// 2026-08-11 and all of which had passed every gate for their whole lifetime because each failed in the
// PERMISSIVE direction (docs/task-archive.md Part 60). Each was mutation-checked: revert that specific fix in
// check-docs.mjs and that test fails. They are not coverage theatre — they are the reason this file exists.
import assert from 'node:assert/strict';
import path from 'node:path';
import { describe, it } from 'node:test';
import { fileURLToPath } from 'node:url';

import {
  CODE_IN_SCOPE, HISTORICAL, IN_SCOPE, IS_SCANNED, agentRulesDrift, checkDocs, liveLineCount, liveLineMask,
} from '../check-docs.mjs';
import { repoFiles } from '../_repo-files.mjs';
import { git, makeRepo, makeTree, recorder, removeTree } from './_fixtures.mjs';

/** One rule, phrased like a real registry entry: a CLAIM shape, short enough to sit inside one wrapped line. */
const claimRule = {
  term: 'available,? (?:but )?not (?:the )?default',
  use: '`X` IS the default as of 3.0',
  why: 'the default changed 2026-08-11',
};
const config = { retiredTerms: [claimRule] };

const repo = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..', '..');
const realConfig = (await import('../../project.config.mjs')).default;

/** Run the gate over a fixture tree with an INJECTED file list (no git fixture needed for the scan itself). */
function run(files, { rules = config } = {}) {
  const dir = makeTree(files);
  const log = recorder();
  try {
    return { code: checkDocs(dir, rules, log, Object.keys(files)), out: log.text() };
  } finally {
    removeTree(dir);
  }
}

describe('check-docs — regression: the three measured defects', () => {
  it('defect 1: catches a claim that spans a LINE WRAP (line-only matching missed every wrapped claim)', () => {
    // The exact shape that sat stale in CLAUDE.md — the file auto-loaded into every session — for the whole
    // window in which it was false, while this gate reported that file clean.
    const { code, out } = run({
      'docs/ranking.md': '# Ranking\n\nThe seam ships `ReciprocalRankFusionPolicy`, available\n'
        + 'but not the default, alongside the multiplicative one.\n',
    });
    assert.equal(code, 1, 'a claim spanning a wrap must be caught');
    assert.match(out, /docs\/ranking\.md:3/, 'reported at the FIRST line of the wrapped pair');
    assert.match(out, /1 use\(s\) of retired vocabulary/);
  });

  it('defect 1b: a wrapped claim is still caught when the wrap falls mid-word-boundary, and only ONCE', () => {
    const { code, out } = run({
      'docs/a.md': 'x\ny available\nnot default z\n',
    });
    assert.equal(code, 1);
    assert.equal((out.match(/docs\/a\.md:/g) ?? []).length, 1, 'one hit, not one per window');
  });

  it('defect 1d: a claim lying wholly on one line is reported ONCE, at that line — not from the window above', () => {
    // Measured over README: three real occurrences reported as six, half at the wrong line, because line
    // N-1's window holds a hit lying wholly on line N.
    const { code, out } = run({ 'docs/a.md': 'an intro line\nthe seam is available but not default here\n' });
    assert.equal(code, 1);
    assert.deepEqual(out.match(/docs\/a\.md:\d+/g), ['docs/a.md:2']);
  });

  it('defect 4: a listed file that cannot be READ fails the run instead of being skipped and counted clean', () => {
    // Only a pending deletion (ENOENT) may be skipped; EISDIR here stands in for a Windows lock or EACCES.
    const dir = makeTree({ 'docs/locked.md/inner.txt': 'x' });
    try {
      assert.throws(() => checkDocs(dir, config, recorder(), ['docs/locked.md']), /docs\/locked\.md: could not be read/);
    } finally { removeTree(dir); }
  });

  it('defect 1c: a claim wrapped onto an INDENTED continuation is still caught (regression)', () => {
    // Demonstrated failure: the join kept the continuation's own leading indentation, so
    // "available," + " " + "      not the default" carried extra spaces between "available," and "not"
    // that the rule's single-space-anchored pattern cannot cross — the claim was invisible.
    const { code, out } = run({
      'docs/a.md': 'The old ranking heuristic remains available,\n'
        + '      not the default in this release.\n',
    });
    assert.equal(code, 1, out);
    assert.match(out, /docs\/a\.md:1/);
  });

  it('defect 2: CLAUDE.md and TASKS.md are IN SCOPE (three startsWith calls silently omitted both)', () => {
    for (const file of ['CLAUDE.md', 'TASKS.md']) {
      const { code, out } = run({ [file]: 'The policy is available but not the default.\n' });
      assert.equal(code, 1, `${file} must be scanned — it is maintained state`);
      assert.match(out, new RegExp(`${file}:1`));
    }
    // …and the scope predicate itself, in both directions.
    for (const p of ['README.md', 'CLAUDE.md', 'TASKS.md', 'docs/x.md', '.claude/rules/y.md'])
      assert.equal(IN_SCOPE(p), true, `${p} should be in scope`);
    for (const p of ['src/Lyntai.Core/README.md', 'tests/notes.md', 'devtools/x.md', 'CONTRIBUTING.md'])
      assert.equal(IN_SCOPE(p), false, `${p} should be out of scope`);
  });

  it('the two files written FOR coding agents are scanned, though neither is .md (D197)', () => {
    // `llms.txt` and `context7.json` name the API to an agent writing code against it — the same claim a
    // README makes — and an extension filter alone reads neither.
    for (const file of ['llms.txt', 'context7.json']) {
      assert.equal(IN_SCOPE(file), true, `${file} should be in scope`);
      const { code, out } = run({ [file]: 'The policy is available but not the default.\n' });
      assert.equal(code, 1, `${file} must be scanned — a coding agent reads it as current`);
      assert.match(out, new RegExp(`${file.replace('.', '\\.')}:1`));
    }
    assert.equal(IN_SCOPE('notes.txt'), false, 'admitted BY NAME, never by extension');
  });

  it('defect 3: the word SUPERSEDED in ordinary PROSE no longer exempts the whole file', () => {
    // The old escape hatch matched `\bSUPERSEDED\b` anywhere in the first 21 lines, so a maintained document
    // whose intro merely said "section X below is superseded" stopped being checked entirely — silently.
    const { code, out } = run({
      'docs/live.md': '# Live design\n\nSection 4 below is SUPERSEDED by the new engine; everything else\n'
        + 'stands.\n\nThe policy is available but not the default.\n',
    });
    assert.equal(code, 1, 'a mention is not a declaration — the file stays checked');
    assert.match(out, /docs\/live\.md:6/);
    assert.doesNotMatch(out, /superseded record\(s\) skipped/);
  });
});

describe('check-docs — the superseded ESCAPE, tightened to a declaration', () => {
  const stale = 'The policy is available but not the default.\n';

  it('exempts an emphasized banner, block-quoted or not', () => {
    for (const banner of [
      '**SUPERSEDED — replaced by the 3.0 design**\n\n',
      '**Status: SUPERSEDED (2026-08-01)**\n\n',
      '> **SUPERSEDED by docs/2026-08-11-x.md**\n\n',
      '# Title\n\n> **Status: SUPERSEDED**\n\n',
    ]) {
      const { code, out } = run({ 'docs/old.md': banner + stale });
      assert.equal(code, 0, `should be exempt: ${JSON.stringify(banner)}`);
      assert.match(out, /1 superseded record\(s\) skipped/);
    }
  });

  it('does not exempt a banner that appears past the opening 21 lines', () => {
    const { code } = run({ 'docs/late.md': '\n'.repeat(25) + '**SUPERSEDED**\n\n' + stale });
    assert.equal(code, 1, 'the escape is an OPENING banner, not any banner');
  });
});

describe('check-docs — drift-ok, the honest annotation', () => {
  it('silences a single-line hit', () => {
    const { code } = run({ 'docs/rule.md': 'Never write "available but not the default". <!-- drift-ok -->\n' });
    assert.equal(code, 0);
  });

  it('silences a WRAPPED hit from either line of the pair', () => {
    const first = run({ 'docs/a.md': 'The policy is available <!-- drift-ok -->\nbut not the default.\n' });
    const second = run({ 'docs/b.md': 'The policy is available\nbut not the default. <!-- drift-ok -->\n' });
    assert.equal(first.code, 0, 'annotating the first line of the pair is enough');
    assert.equal(second.code, 0, 'annotating the second line of the pair is enough');
  });
});

describe('check-docs — CHANGELOG.md is historical only BELOW its first released heading', () => {
  // docs/task-archive.md Part 53, closed 2026-08-11. The wholesale exemption rested on records being "accurate BY using
  // the vocabulary of their day" — true of a released section, false of `## Unreleased`, which describes
  // behaviour that has not shipped and can still change under the words describing it. Measured 2026-08-09:
  // the RRF entry kept asserting the pre-fix tie behaviour AND its retired justification after the code
  // changed, the gate reported 39 docs clean, and a human found it.
  const stale = 'RRF is available but not the default.';
  const changelog = (...body) => ({ 'CHANGELOG.md': `# Changelog\n\n${body.join('\n')}\n` });

  it('IS IN SCOPE AT ALL — the half that made the first attempt at this inert', () => {
    // `IN_SCOPE` runs BEFORE the historical filter, and it never listed CHANGELOG.md. So narrowing the
    // exemption changed nothing: the file was already excluded one step earlier, and the gate reported the
    // same clean run either way. Found 2026-08-11 by probing the gate rather than trusting its green line.
    assert.equal(IN_SCOPE('CHANGELOG.md'), true);
    assert.equal(IS_SCANNED('CHANGELOG.md'), true, 'partly historical is still read');
    assert.equal(IS_SCANNED('docs/task-archive.md'), false, 'wholly historical is not');
  });

  /**
   * `docs/DECISIONS.md` is a CURRENT-STATE record as of 2026-08-14 — every entry states what is true now,
   * so unlike the task archive it has no historical half and no exemption. Pinned because it briefly had
   * one: a frozen companion file was carved out of the scan, and deleting that file without removing the
   * exemption would have left a rule matching nothing — the rot `check-api-vocabulary`'s allowances fail on.
   */
  it('gives the decision record NO historical exemption — it is maintained state', () => {
    assert.equal(IN_SCOPE('docs/DECISIONS.md'), true);
    assert.equal(IS_SCANNED('docs/DECISIONS.md'), true);
    assert.equal(run({ 'docs/DECISIONS.md': `${stale}\n` }).code, 1);

    assert.ok(!HISTORICAL.some((re) => re.test('docs/decisions-archive.md')),
      'the deleted archive must not leave an exemption behind');
  });

  /**
   * The document archive (D400, D401) is exempt by its BANNER, never by its folder: a folder exemption would
   * also take it out of `check-links`, which must keep reading the measurement archive, and would hide a live
   * document moved there without one.
   */
  it('exempts an archived document by its banner, never by its folder (D400, D401)', () => {
    assert.equal(IS_SCANNED('docs/archive/a-finished-study.md'), true);
    assert.ok(!HISTORICAL.some((re) => re.test('docs/archive/a-finished-study.md')));
    assert.equal(run({ 'docs/archive/a-finished-study.md': `${stale}\n`, 'docs/guide.md': 'current\n' }).code, 1,
      'an unbannered file in the archive is maintained state');
    assert.equal(run({
      'docs/archive/a-finished-study.md': `> **SUPERSEDED — kept as evidence (D401).**\n\n${stale}\n`,
      'docs/guide.md': 'current\n',
    }).code, 0);
  });

  it('CATCHES a stale claim under ## Unreleased', () => {
    const { code, out } = run(changelog('## Unreleased', '', `- ${stale}`, '', '## 2.5.0 — 2026-08-08', '', '- old'));
    assert.equal(code, 1);
    assert.match(out, /CHANGELOG\.md:5/, 'reported at its real line — the scan is a PREFIX, so numbers hold');
  });

  it('leaves the same claim alone below the first released heading', () => {
    const { code } = run(changelog('## Unreleased', '', '- something new', '', '## 2.5.0 — 2026-08-08', '',
      `- ${stale}`));
    assert.equal(code, 0, 'a released section is accurate BY using the vocabulary of its day');
  });

  it('never joins the last live line to the first historical one', () => {
    // The two-line window is what catches a claim spanning a wrap; it must not manufacture one across the
    // boundary, which would report a released section through a live line's coat-tails.
    const { code } = run(changelog('## Unreleased', '', '- RRF is available', '## 2.5.0 — 2026-08-08',
      'but not the default'));
    assert.equal(code, 0);
  });

  it('treats a CHANGELOG with nothing released yet as entirely live', () => {
    const { code, out } = run(changelog('## Unreleased', '', `- ${stale}`));
    assert.equal(code, 1);
    assert.match(out, /CHANGELOG\.md:5/);
  });

  it('honours drift-ok inside the live prefix', () => {
    const { code } = run(changelog('## Unreleased', '', `- ${stale} <!-- drift-ok -->`, '', '## 2.5.0 — x'));
    assert.equal(code, 0);
  });

  it('masks the design record so ONLY its INLINE dated amendments are live (D164)', () => {
    // The frozen v0.1 design record interleaves seeds (kept verbatim, exempt) with dated amendments —
    // and the amendments come in TWO tiers the document's own convention distinguishes. An inline
    // `*(date: …)*` states the CURRENT contract and is live; a `> **Amendment**` blockquote is a period
    // record (a shipping summary, a superseded policy statement), measured at 49 retired-vocabulary hits
    // across 157 lines that are each accurate for their day — the cry-wolf ratio this repository refuses
    // to gate. The mask keys on that existing syntax, so re-scoping the exemption cost no new markup.
    const lines = [
      '## 5.1 The seam',                                        // 0: seed prose — historical
      'public interface ILlmProvider { }',                      // 1: seed code — historical
      '',                                                       // 2
      '*(2026-09-15: the enum is now `ProviderVerdict` and',    // 3: inline amendment — LIVE
      'the canonical statement moved.)*',                       // 4: …to its closing `)*` — LIVE
      '',                                                       // 5
      'More seed prose kept verbatim.',                         // 6: historical
      '> **Amendment (2026-08-04): the router grew a door.**',  // 7: blockquote amendment — a period RECORD
      '> Its second line is still that record.',                // 8: exempt with it
      '',                                                       // 9
      'Trailing seed prose.',                                   // 10: historical
    ];
    const mask = liveLineMask('docs/2026-07-17-lyntai-design.md', lines);
    assert.deepEqual(
      mask,
      [false, false, false, true, true, false, false, false, false, false, false],
      'inline amendment units live, everything else — seeds and period blockquotes — record');

    assert.equal(liveLineMask('docs/anything-else.md', lines), null, 'an ordinary document has no mask');
    const changelog = ['# Changelog', '## Unreleased', '- a thing', '## 2.5.0 — x', '- old'];
    assert.deepEqual(
      liveLineMask('CHANGELOG.md', changelog),
      [true, true, true, false, false],
      'a prefix-shaped file renders as a prefix-shaped mask');
  });

  it('flags a retired claim inside a design-record AMENDMENT, and not in the seed beside it', () => {
    const seedOnly = [
      '# design', '',
      `The seed says: ${stale}.`, '',
      '*(2026-09-19: this amendment is clean.)*', '',
    ].join('\n');
    const clean = run({ 'docs/2026-07-17-lyntai-design.md': seedOnly });
    assert.equal(clean.code, 0, clean.out);

    const inAmendment = [
      '# design', '',
      'Seed prose, kept verbatim.', '',
      `*(2026-09-19: today ${stale}, which is a live claim.)*`, '',
    ].join('\n');
    const dirty = run({ 'docs/2026-07-17-lyntai-design.md': inAmendment });
    assert.equal(dirty.code, 1, dirty.out);
    assert.match(dirty.out, /2026-07-17-lyntai-design\.md:5/);
  });

  it('counts the live lines: everything above the first `## <major>.<minor>.<patch>` heading', () => {
    const lines = ['# Changelog', '', '## Unreleased', '', '- a thing', '', '## 2.5.0 — 2026-08-08', '', '- old'];
    assert.equal(liveLineCount('CHANGELOG.md', lines), 6, 'the boundary heading itself is not live');
    assert.equal(liveLineCount('CHANGELOG.md', ['# Changelog', '## Unreleased']), 2, 'nothing released yet');
    assert.equal(liveLineCount('docs/design.md', lines), Infinity, 'an ordinary document is live throughout');
  });
});

describe('check-docs — the CODE tiers, comment lines only', () => {
  it('catches a retired claim in an XML doc comment, which nothing gated before', () => {
    // The measured hole: the compiler resolves `<see cref>` and NOTHING else, so a claim in a `<c>` tag or a
    // `//` comment was checked by no gate at all. `check-api-vocabulary` covers retired IDENTIFIERS on the
    // frozen surface; a retired CLAIM had no owner.
    const { code, out } = run({ 'src/A.cs': '/// <summary>RRF is available but not the default.</summary>\nclass A;\n' });
    assert.equal(code, 1, out);
    assert.match(out, /src\/A\.cs:1/);
  });

  it('IGNORES the same words in a string literal — data the program uses, not a claim', () => {
    // The narrowing `check-links` already applies to its own code scan. A prompt, a SQL fragment or a test
    // fixture may legitimately contain any phrase; only a comment asserts something to a reader.
    const { code, out } = run({ 'src/A.cs': 'const string S = "available but not the default";\nclass A;\n' });
    assert.equal(code, 0, out);
  });

  it('blanks non-comment lines rather than dropping them, so line numbers stay true', () => {
    const text = 'class A;\n\n\n/// RRF is available but not the default\nclass B;\n';
    const { code, out } = run({ 'src/A.cs': text });
    assert.equal(code, 1);
    assert.match(out, /src\/A\.cs:4/, 'the hit must report its REAL line, not its index among comments');
  });

  it('catches a claim wrapped across two `///` lines (regression)', () => {
    // `twoLineWindows` trims a continuation's leading INDENTATION before the join, but a comment line keeps
    // its own `///` marker even after that trim — the marker sits between the two halves of the claim, and
    // a pattern anchored on single-space adjacency still cannot cross it. Demonstrated failing even
    // unindented, because the marker alone is enough to break the join.
    const text = '/// The old ranking heuristic remains available,\n/// not the default in this release.\n';
    const { code, out } = run({ 'src/A.cs': text });
    assert.equal(code, 1, out);
    assert.match(out, /src\/A\.cs:1/);
  });

  it('…and still catches it when the `///` continuation is INDENTED too', () => {
    const text = '    /// The old ranking heuristic remains available,\n'
      + '          /// not the default in this release.\n';
    const { code, out } = run({ 'src/A.cs': text });
    assert.equal(code, 1, out);
  });

  it('…and with an ordinary `//` marker, not just `///`', () => {
    const text = '    // The old ranking heuristic remains available,\n'
      + '          // not the default in this release.\n';
    const { code, out } = run({ 'src/A.cs': text });
    assert.equal(code, 1, out);
  });

  it('honours drift-ok on a comment line, the same escape prose uses', () => {
    const line = '/// available but not the default — drift-ok: names the retired default deliberately\nclass A;\n';
    assert.equal(run({ 'src/A.cs': line }).code, 0);
  });

  it('scans devtools/ EXCEPT the files that quote retired vocabulary by design', () => {
    // The registry quotes every term it bans, the published-id roster quotes retired package ids, and the
    // guards' tests use the terms as fixtures. Excluding the whole tier once hid a stale claim in a script.
    assert.equal(run({ 'devtools/project.config.mjs': '// available but not the default\n' }).code, 0);
    assert.equal(run({ 'devtools/nuget-unlist.mjs': '// available but not the default\n' }).code, 0);
    assert.equal(run({ 'devtools/scripts/__tests__/x.test.mjs': '// available but not the default\n' }).code, 0);
    assert.equal(run({ 'devtools/scripts/x.mjs': '// available but not the default\n' }).code, 1);
  });

  it('reads a /* */ and JSDoc block, line by line, as it reads a run of // lines', () => {
    const jsdoc = '/**\n * available but not the default\n */\nexport const x = 1;\n';
    assert.equal(run({ 'devtools/scripts/x.mjs': jsdoc }).code, 1, 'a JSDoc line is prose');
    assert.equal(run({ 'src/A.cs': '/* available but not the default */\nclass A;\n' }).code, 1, 'a one-line block');
    assert.equal(run({ 'src/A.cs': '/*\n  available but not the\n  default\n*/\nclass A;\n' }).code, 1,
      'a claim wrapped across two block lines joins like prose');
    assert.equal(run({ 'src/A.cs': '/** available but not the default */\nclass A;\n' }).code, 1);
  });

  it('a block ends at its closer: code after it and a trailing comment on a code line stay out', () => {
    assert.equal(run({ 'src/A.cs': '/* fine */\nvar s = "available but not the default";\n' }).code, 0, 'code after the block');
    assert.equal(run({ 'src/A.cs': 'var x = 1; // available but not the default\n' }).code, 0,
      'a trailing // is out of scope, as docs/GATES.md §check-docs says');
    assert.equal(run({ 'src/A.cs': 'var s = "/*";\nvar t = "available but not the default";\n' }).code, 0,
      'a block opener not at the start of a line opens nothing');
  });

  it('scans tests/ and bench/, not just src/ — the tiers a review would forget', () => {
    assert.equal(run({ 'tests/T.cs': '// available but not the default\nclass T;\n' }).code, 1);
    assert.equal(run({ 'bench/B.cs': '// available but not the default\nclass B;\n' }).code, 1);
  });

  it('the widened scope reaches the code tiers of the real tree — hundreds of files, not 45', () => {
    // Whether the tree is CLEAN is verify's question; this pins only that the scope still matches.
    assert.ok(repoFiles(repo).filter(CODE_IN_SCOPE).length > 100);
  });
});

describe('check-docs — what is deliberately NOT scanned', () => {
  it('skips the task archive, which is accurate BY using the vocabulary of its day', () => {
    const { code } = run({ 'docs/task-archive.md': 'RRF is available but not the default.\n' });
    assert.equal(code, 0);
  });

  it('skips non-prose files, and scans .html as well as .md', () => {
    const skipped = run({ 'docs/notes.txt': 'available but not the default\n' });
    assert.equal(skipped.code, 0, '.txt is not prose this gate owns');
    const page = run({ 'docs/design.html': '<p>available but not the default</p>\n' });
    assert.equal(page.code, 1, 'the published design PAGE is tracked prose and is scanned');
  });

  it('FAILS when the registry is empty — a renamed config key must not disarm the gate silently', () => {
    const { code, out } = run({ 'docs/x.md': 'available but not the default\n' }, { rules: { retiredTerms: [] } });
    assert.equal(code, 1);
    assert.match(out, /no retired terms configured/);
  });
});

describe('check-docs — the report', () => {
  it('groups hits by rule and teaches the replacement', () => {
    const { code, out } = run({
      'docs/one.md': 'available but not the default\n',
      'docs/two.md': 'x\navailable but not the default\n',
    });
    assert.equal(code, 1);
    assert.match(out, /docs\/one\.md:1/);
    assert.match(out, /docs\/two\.md:2/);
    assert.match(out, /say `X` IS the default as of 3\.0 instead/);
    assert.match(out, /why: the default changed 2026-08-11/);
  });
});

describe('check-docs — the tracked-file list', () => {
  it('returns a NON-ASCII path unquoted, so a CJK-named doc is actually scanned', (t) => {
    // Without `-z`, git C-quotes such a path (`"docs/\347\201\265\345\217\260.md"`); the read then fails and
    // check-docs' own `catch` skips the file — never scanned, never reported as unscanned. Measured
    // 2026-08-11 while writing these tests; the same root cause as check-sensitive's twin.
    const dir = makeRepo({ 'docs/灵台.md': 'available but not the default\n' });
    t.after(() => removeTree(dir));
    git(dir, ['add', '.']);

    const files = repoFiles(dir);
    assert.deepEqual(files, ['docs/灵台.md'], 'the path must arrive raw, not C-quoted');

    const log = recorder();
    assert.equal(checkDocs(dir, config, log), 1, 'and the file must actually be scanned');
    assert.match(log.text(), /docs\/灵台\.md:1/);
  });
});

describe('check-docs — fail-closed on an empty scan', () => {
  it('an empty listing FAILS rather than printing a tick', () => {
    // check-api-vocabulary's rule, which this gate was missing until 2026-08-15. A scanner that reports
    // success over zero files is the most permissive failure there is: every check above it is vacuous and
    // the output is indistinguishable from a genuinely clean tree.
    const log = recorder();
    assert.equal(checkDocs('/nowhere', config, log, []), 1);
    assert.match(log.text(), /found no maintained documents/);
    assert.match(log.text(), /proves nothing/);
  });

  it('a caller-supplied list with no maintained doc in it still PASSES', () => {
    // The other direction, and the reason the guard is not simply `tracked.length === 0`: a commit that
    // touches only `src/` legitimately has nothing for this gate to read. Only the FULL-TREE path can
    // indict IN_SCOPE, because only there is a zero impossible — README, CLAUDE.md and TASKS.md guarantee
    // three. Written after the first shape of this guard broke check-encoding's binary-only test.
    const { code, out } = run({ 'src/a.cs': '// nothing to see\n' });
    assert.equal(code, 0, out);
  });
});

describe('check-docs — `drift-ok` must not silence the line ABOVE it', () => {
  it('a drift-ok on line N+1 does not excuse a stale claim that stands alone on line N', () => {
    // The escape covers the joined window so that annotating EITHER line of a wrapped passage is enough —
    // correct, and the reason it reads line N+1 at all. But it was applied before the line-alone test too,
    // so an ordinary line inherited the exemption of whatever happened to follow it. Two unrelated
    // paragraphs is all it takes: the second legitimately names the retired thing and is annotated, and the
    // first silently stops being checked. Found 2026-08-15.
    const { code, out } = run({
      'docs/a.md': 'The ranking policy is available, not default in 3.0.\n'
        + 'The rule below bans that phrasing deliberately. drift-ok\n',
    });
    assert.equal(code, 1, out);
    assert.match(out, /docs\/a\.md:1/);
  });

  it('but a drift-ok on either line of a WRAPPED claim still excuses it', () => {
    // The behaviour that must survive the fix — this is why the window reads N+1 in the first place.
    const { code, out } = run({
      'docs/b.md': 'The ranking policy is available,\nnot default in 3.0. drift-ok\n',
    });
    assert.equal(code, 0, out);
  });
});

describe('check-docs — the withdrawn position rule, broadened (docs/task-archive.md Part 133)', () => {
  // Driven against the REAL registry entry rather than a fixture rule: the subject under test IS that
  // entry's pattern, and a fixture would only re-prove that the scanner works.
  const positionRule = realConfig.retiredTerms.find(
    (r) => r.term.includes('[Pp]osition') && r.term.includes('[Rr]ank'));
  const only = { retiredTerms: [positionRule] };

  it('the registry still HAS the rule these tests are about', () => {
    // Without this the three below pass vacuously the moment the entry is renamed away — the "a filter
    // matching nothing passes vacuously" trap this file already records from the other direction.
    assert.ok(positionRule, 'no retiredTerms entry matched the position/rank shape');
  });

  it('bites a CAPITALISED connector, which the article-requiring version let straight through', () => {
    // The exact form Part 133 measured as escaping. Replaying the known-bad lowercase sentence instead is
    // what let the previous narrowing pass its own author's check.
    assert.equal(run({ 'docs/x.md': 'so position IS the rank for that source\n' }, { rules: only }).code, 1);
  });

  it('bites with NO article, which the old pattern required only to dodge one legitimate line', () => {
    assert.equal(run({ 'docs/x.md': 'treating list position as rank\n' }, { rules: only }).code, 1);
  });

  it('does NOT cover the `ranked by position` paraphrase, which was measured and REFUSED', () => {
    // 15 hits across the tree, most of them ReciprocalRankFusionPolicy describing what it legitimately
    // does — reciprocal rank fusion ranks by position within each source's own list, which is the
    // algorithm and not the withdrawn rule. Its false positives are legitimate authorial choices, the
    // shape pitfalls.md records as untightenable, so the branch was refused rather than shipped behind
    // six annotations. Pinned so the gap is a decision somebody can find, not an oversight.
    assert.equal(run({ 'docs/x.md': 'ranks by position within the candidate set\n' }, { rules: only }).code, 0);
  });
});


describe('check-docs — the retiredApiNames ↔ retiredTerms PAIRING audit (the D157 gap)', () => {
  // The measured defect this closes: D157's renames entered `retiredApiNames` (the baseline registry) and
  // never `retiredTerms`, so README recommended a deleted registration for a day while every gate reported
  // clean. The audit fails the gate the moment a `names` entry is neither prose-paired nor exempted, so the
  // prose half of a rename is decided at rename time. Auto-DERIVING the prose rules instead was built first
  // and refused on measurement — 1,861 hits, mostly records and live-elsewhere vocabulary.
  const apiEntry = {
    names: ['FrobnicateProvider', 'AddFrobnicateProvider'],
    use: '`AddWidgetProvider(dir)`',
    why: 'D999 folded it into the widget provider',
  };

  it('FAILS an entry whose names no hand-written prose rule matches, naming the unpaired names', () => {
    const { code, out } = run(
      { 'docs/clean.md': 'nothing retired here\n' },
      { rules: { retiredTerms: [claimRule], retiredApiNames: [apiEntry] } });
    assert.equal(code, 1, out);
    assert.match(out, /AddFrobnicateProvider/, 'the unpaired name is named');
    assert.match(out, /unpaired/);
  });

  it('an entry fully matched by hand-written rules needs nothing, and only PARTIAL coverage names the residue', () => {
    const hand = { term: '\\bFrobnicateProvider\\b', use: 'use the widget provider', why: 'D999' };
    const { code, out } = run(
      { 'docs/clean.md': 'nothing retired here\n' },
      { rules: { retiredTerms: [claimRule, hand], retiredApiNames: [apiEntry] } });
    assert.equal(code, 1, 'AddFrobnicateProvider is still uncovered');
    assert.match(out, /\[AddFrobnicateProvider\]/, 'only the residue is reported, not the covered name');

    const both = { term: '\\bFrobnicateProvider\\b|\\bAddFrobnicateProvider\\b', use: 'x', why: 'y' };
    assert.equal(run(
      { 'docs/clean.md': 'nothing retired here\n' },
      { rules: { retiredTerms: [claimRule, both], retiredApiNames: [apiEntry] } }).code, 0);
  });

  it('proseExempt with a reason records that no safe prose rule exists for a word-shaped entry', () => {
    const exempt = { names: ['Flags'], use: 'named options', why: 'D76', proseExempt: 'an ordinary word prose uses legitimately' };
    const { code } = run(
      { 'docs/guide.md': 'Flags on an options object read as booleans.\n' },
      { rules: { retiredTerms: [claimRule], retiredApiNames: [exempt] } });
    assert.equal(code, 0, 'exempted AND the word stays legal in prose');
  });

  it('FAILS a proseExempt with no reason — an unexplained escape is a silent exclusion', () => {
    const bad = { ...apiEntry, proseExempt: '  ' };
    const { code, out } = run(
      { 'docs/clean.md': 'nothing retired here\n' },
      { rules: { retiredTerms: [claimRule], retiredApiNames: [bad] } });
    assert.equal(code, 1);
    assert.match(out, /proseExempt/);
  });

  it('FAILS a proseExempt whose names are ALL hand-covered — a dead escape rots', () => {
    const hand = { term: '\\bFrobnicateProvider\\b|\\bAddFrobnicateProvider\\b', use: 'x', why: 'y' };
    const dead = { ...apiEntry, proseExempt: 'no longer needed, which is the point' };
    const { code, out } = run(
      { 'docs/clean.md': 'nothing retired here\n' },
      { rules: { retiredTerms: [claimRule, hand], retiredApiNames: [dead] } });
    assert.equal(code, 1);
    assert.match(out, /doing nothing|dead/i);
  });

  it('a pattern-shaped entry audits nothing — a SHAPE has no finite name list to pair', () => {
    const shape = { pattern: 'Frobnicate\\w*', use: 'x', why: 'y' };
    const { code } = run(
      { 'docs/guide.md': 'FrobnicateThing appears here.\n' },
      { rules: { retiredTerms: [claimRule], retiredApiNames: [shape] } });
    assert.equal(code, 0);
  });
});

describe('check-docs — the agent rules: README is the copy llms.txt and context7.json must equal (D197)', () => {
  const block = (...rules) => `<!-- agent-rules:begin — canonical -->\n${rules.map((r) => `- ${r}`).join('\n')}\n<!-- agent-rules:end -->\n`;
  const readme = `# Widget\n\n${block('Inject `ITextClient`.', 'A failure is a verdict.')}`;
  const llms = `# Widget\n\n> A library.\n\n${block('Inject `ITextClient`.', 'A failure is a verdict.')}`;
  const context7 = JSON.stringify({ rules: ['Inject `ITextClient`.', 'A failure is a verdict.'] });

  it('is silent while the three agree, and while README carries no block at all', () => {
    assert.deepEqual(agentRulesDrift({ readme, llms, context7 }), []);
    assert.deepEqual(agentRulesDrift({ readme: '# Widget\n', llms: null, context7: null }), []);
  });

  it('names the file that drifted, and the first rule that differs', () => {
    const edited = JSON.stringify({ rules: ['Inject `ITextClient`.', 'A failure throws.'] });
    const drift = agentRulesDrift({ readme, llms, context7: edited });
    assert.equal(drift.length, 1);
    assert.match(drift[0], /context7\.json/);
    assert.match(drift[0], /A failure throws/);
  });

  it('reports a MISSING copy rather than passing it — a deleted file is the loudest drift', () => {
    const drift = agentRulesDrift({ readme, llms: null, context7: '{ "rules": 3 }' });
    assert.equal(drift.length, 2);
    assert.match(drift.join('\n'), /llms\.txt/);
    assert.match(drift.join('\n'), /context7\.json/);
  });

  it('fails the gate on a drifted copy, alongside the vocabulary scan', () => {
    const { code, out } = run({
      'README.md': readme,
      'llms.txt': `# Widget\n\n${block('Inject `ITextClient`.')}`,
      'context7.json': context7,
    });
    assert.equal(code, 1);
    assert.match(out, /llms\.txt/);
  });
});
