# Working here

One npm package, `lyntai`: long-term memory in SQLite, ported from the memory of Lyntai for .NET. Memory only: no agents, no
model clients, no server.

- The .NET library's behaviour is the design. Port it, do not redesign it; its form (containers, builders, an interface for each
  policy) stays behind. What can be a function is a function.
- Table and column names in `src/schema.ts` are the .NET library's, so its files open here; only the vectors and the index of
  pairs are our own. Add columns; never rename one or give it another meaning.
- No runtime dependencies. A model is a function the application passes in.
- `npm test` checks the types and runs the tests from source; Node strips the types, so only erasable syntax. `npm run build`
  writes `dist/`.
- Tests say what the memory does. Files they need go under `.tmp/`, which git ignores, never the system's temporary folder.
- The repository will be public: no machine paths, names of private projects or accounts, in files or in commit messages.
- The README is the only documentation.
