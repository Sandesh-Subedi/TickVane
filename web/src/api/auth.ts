import { UserManager, WebStorageStateStore, InMemoryWebStorage } from 'oidc-client-ts';

/**
 * Authentication.
 * - Production: OIDC Authorization Code + PKCE against Cognito/Auth0/Entra (no client secret in the browser).
 * - Local dev: a short-lived token from the gateway's /dev/token (only exists in Development).
 * Tokens are held in memory, never localStorage, so an XSS bug cannot exfiltrate a long-lived credential.
 */
const env = import.meta.env;
export const API_BASE = (env.VITE_API_BASE_URL as string | undefined) ?? 'http://localhost:8080';
const authority = env.VITE_OIDC_AUTHORITY as string | undefined;

const userManager = authority
  ? new UserManager({
      authority,
      client_id: env.VITE_OIDC_CLIENT_ID as string,
      // BASE_URL is '/' locally and '/TickVane/' on GitHub Pages.
      redirect_uri: `${window.location.origin}${import.meta.env.BASE_URL}`,
      post_logout_redirect_uri: `${window.location.origin}${import.meta.env.BASE_URL}`,
      response_type: 'code',
      scope: ['openid', (env.VITE_OIDC_SCOPE as string | undefined) ?? 'market-data.read'].filter(Boolean).join(' '),
      automaticSilentRenew: true,
      userStore: new WebStorageStateStore({ store: new InMemoryWebStorage() }),
    })
  : null;

let devToken: { value: string; expiresAt: number } | null = null;

export async function getAccessToken(): Promise<string> {
  if (userManager) {
    if (window.location.search.includes('code=')) {
      await userManager.signinRedirectCallback();
      window.history.replaceState({}, document.title, window.location.pathname);
    }
    const user = await userManager.getUser();
    if (!user || user.expired) {
      await userManager.signinRedirect();
      return new Promise(() => {}); // navigating away
    }
    return user.access_token;
  }

  if (devToken && devToken.expiresAt - Date.now() > 60_000) return devToken.value;
  const res = await fetch(`${API_BASE}/dev/token`, { method: 'POST' });
  if (!res.ok) throw new Error(`Dev token request failed (${res.status}). Is the gateway running in Development?`);
  const body = (await res.json()) as { access_token: string; expires_in: number };
  devToken = { value: body.access_token, expiresAt: Date.now() + body.expires_in * 1000 };
  return devToken.value;
}
