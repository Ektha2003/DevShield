# Workspace route troubleshooting and fix

## Finding

The public page and GitHub sign-in were working, but opening `/app` mounted the authenticated application shell. In `Shell`, Zustand selectors returned new arrays (`[state.collapsed, state.toggleSidebar]` and `[state.light]`) on every snapshot read. With Zustand's external-store subscription, those unstable values can trigger React's `getSnapshot should be cached` warning and prevent the workspace UI from rendering.

The selectors now return each primitive or function directly. The React Query client is also created per `App` instance so a previous mount cannot leave authentication data cached across a newly mounted app.

If `/app` cannot validate a session, it now shows an explicit recovery message instead of silently sending the user to `/`. Confirm the browser remains on `https://localhost:5173` for both OAuth callback and workspace access; the Secure `__Host-` cookies are tied to that host and HTTPS origin.

## Verification

- `npm run test` in `frontend`: 12 tests passed, 4 test files passed.
- `npm run build` in `frontend`: TypeScript check and Vite production build passed.
- Live local check: `https://localhost:5173/app` returned the SPA document. The command-line `/api/v1/auth/me` probe returned 401 because it had no browser session cookies; this does not validate the user's browser session.

The real GitHub browser session was not available to the automated test. After refreshing Vite in the browser, click **Open workspace** again. If the recovery screen appears, use **Try again**; if the session remains unavailable, sign in again at the same HTTPS localhost origin.
