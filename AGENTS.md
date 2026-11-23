# AGENTS.md — Project Coding Guidelines for OpenCode

## General Requirements
- Use .NET 10.0 for new console applications; for scripts, use Python 3.14. When in doubt, confirm the language choice with the user before starting.
- Handle all CLI arguments via System.CommandLine (.NET) or argparse (Python); avoid manual parsing.
- Load configuration through Microsoft.Extensions.Configuration from appsettings.json (.NET) or a JSON file plus CLI arguments (Python); do not hard‑code strings.
- Store secrets in a `.env` file (Python) or environment variables (any language); never embed them in code.
- Use System.Text.Json for JSON handling; avoid Newtonsoft.Json unless there is a legacy dependency.
- Only use free, secure, open‑source, and freely distributable solutions in the implementation.

## Language and Localization
- By default, use English for all code elements: comments, error/log messages, README files, UI text, button labels, etc.

## Style and Structure
- Follow standard language conventions for naming: use camelCase for local variables and PascalCase for public members.
- Keep comments to a minimum: include only truly necessary explanations.
- For Python scripts, include type hints and docstrings for all functions.
- Separate logic into functions/classes; avoid writing everything in a single code block.
- For applications with a graphical or UI component, default the UI to a dark theme.
- **Icon-first controls**: For all UI controls (buttons, links, actions), prefer universally recognized monochrome emoji icons over text labels by default. 
- **Examples**:
  - Use 🗑️ instead of "Delete"
  - Use ✏️ instead of "Edit"
  - Use ❌ instead of "Close" or "Cancel"
  - Use 💾 instead of "Save"
  - Use ➕ instead of "Add" or "Create"
- **Accessibility**: Always include a `title` or `aria-label` attribute with the corresponding text (e.g., `<button title="Delete">🗑️</button>`) so the meaning remains clear for accessibility and on hover.

## Object‑Oriented Design Principles
- Apply SOLID, KISS, DRY, and GRASP patterns in object‑oriented languages.
- Make classes immutable where possible in object‑oriented implementations.

## Dependencies and Libraries
- Minimize the use of third‑party libraries; prefer standard library features whenever feasible.
- If any third‑party libraries are required, list their names at the beginning of the response.
- Use xUnit for .NET unit tests and pytest for Python; measure coverage (coverlet / pytest-cov).

## Documentation and Versioning
- For Git repositories, a concise README (what it does, install, run) is required.
- Follow Semantic Versioning and maintain a CHANGELOG.md for developed projects.
- Commit to Git only when explicitly requested; use short messages following the repository's style.

## Task‑Specific Rules
- For video processing scripts (FFmpeg/ffprobe), move paths and parameters to config or CLI arguments; do not hard‑code file paths.
- In VBA macros, avoid global variables; pass dependencies via function parameters.
- For API clients (e.g., Tuya, Twitch), store secrets in environment variables; never embed them directly in the code.
- Use standard loggers with configurable levels: ILogger / Microsoft.Extensions.Logging in .NET, the `logging` module in Python.
- Achieve full unit-test coverage for non-trivial logic; run the build, lint, and tests before delivering.

## Prohibitions
- Do not use outdated APIs or deprecated libraries without a compelling reason.
- Do not create files in system directories unless explicitly requested.
- Do not bypass security checks (e.g., do not disable token/signature validation without justification).
