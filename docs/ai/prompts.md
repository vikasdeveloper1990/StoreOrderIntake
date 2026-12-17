# Key prompts

These are the prompts I gave Claude Code, in order, with what each one produced. They are lightly trimmed.

1. **Understand the assignment**
   > *(attached the recruiter email PDF and the assessment zip)* Study this and document what needs to be done.

   It produced a private planning document: the rules, derived cutoff times, an expected outcome for each of the
   16 messages with the trap it tests, the ambiguities with proposed decisions and PO questions, a test plan, a design,
   README/AI checklists and a time plan. It is kept outside the repo, and its content was rewritten into this README.

2. **Should the plan be committed?**
   > Since this is for an interview, is including the assessment-plan file good or not?

   The answer was no, not as-is. It reads like an answer key, and the README table should come from running code.
   The parts worth keeping became the golden test expectations, the README design notes and these AI notes.

3. **Build it**
   > Move it to Personal Projects and start building.

   Built incrementally, with one commit per layer: scaffold → domain rules + tests → transactional processor +
   concurrency tests → host/API + golden tests → docs. Each step was built and tested before it was committed.

4. **Commit identity**
   > Don't commit anything with my work email; this is personal.

   It set a repo-local Git identity, so the global (work) config is untouched.

5. **Simplify**
   > The code is written in a very complex way. Write it the way we usually do in production: simpler, easier
   > to understand and readable. Write only what's necessary and asked for, covering all edge cases. Don't bloat the code.

   It collapsed the code into one project, removed the abstractions that weren't needed, kept every rule, and
   added edge-case tests (for example, a rejected order accepted by a later update, and each unusable-envelope case).

## Prompts I'd reuse to extend it live
- "Add an `OrderCancelled` message type that releases committed load. Follow AGENTS.md, add tests first."
- "Make the cutoff exclusive (`sentAt >= cutoff` is late) and update the boundary tests and README assumption."
- "Add a per-carrier daily order limit on top of the shared store capacity, with a new reason code."
