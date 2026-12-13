# Workspace refresh, 2026-12-11

User report “when I refesh the site then the loader is in left top corner”. Scoped viewport sizing and centering to the root loader in frontend/src/App.css. Added a delayed session response in frontend/e2e/landing.spec.ts to measure the spinner and label after reload.

Run from the project root, `npm --prefix frontend run test:e2e -- -g "workspace refresh centers"` passed at 1280×800 and 375×812 within 3 CSS pixels of center. `npm --prefix frontend run lint` and `npm --prefix frontend run build` passed with a React compiler directive warning during bundling. GPT-6.2-astra. Reasoning effort and human review await confirmation.
