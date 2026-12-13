@AGENTS.md

# Claude Code notes

AGENTS.md (imported above) is the single source of truth for this project. Put shared rules there, not here. This file holds only what is specific to Claude Code.

- **After `/compact` or on resume.** Claude Code loads this file and AGENTS.md again; follow AGENTS.md §22 before continuing. A compaction summary is not a source: check its paths, line numbers and test counts in the code.
- **Memory.** Don't save to auto-memory anything that AGENTS.md, README.md or `docs/` already says. When the user sets a lasting project rule, propose adding it to AGENTS.md so every agent gets it, rather than keeping it only in memory.
- **Large files.** `wwwroot/js/graduate-apply.js` (~2,800 lines) and `wwwroot/js/admin.js` (~2,000) are big. Grep for the section banner (`* 5) API`) or the function name, then Read with `offset`/`limit`; don't read them whole. Use an Explore subagent for sweeps across many files.
- **Running the app.** Start it with Bash `run_in_background` (AGENTS.md §17 has the commands). For a throwaway run, use the session scratchpad as `Storage:Root`. Stop the processes you started by PID.
