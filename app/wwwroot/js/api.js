// Praat met de API. Alles wat de SPA weet, komt van hier.

import { Auth0Client } from '../lib/auth0-spa-js/auth0-spa-js.production.esm.js';

let client = null;
let profile = null;

export async function initAuth() {
    const config = await (await fetch('/config')).json();

    client = new Auth0Client({
        domain: config.domain,
        clientId: config.clientId,
        authorizationParams: {
            audience: config.audience,
            redirect_uri: window.location.origin,
            scope: 'openid profile email',
        },
        cacheLocation: 'memory',
        useRefreshTokens: false,
    });

    const query = new URLSearchParams(window.location.search);
    if (query.has('state') && (query.has('code') || query.has('error'))) {
        try {
            const result = await client.handleRedirectCallback();
            const target = (result.appState && result.appState.target) || '#/inbox';
            window.history.replaceState({}, document.title, window.location.pathname + target);
        } catch (error) {
            window.history.replaceState({}, document.title, window.location.pathname);
            throw error;
        }
    }

    profile = (await client.getUser()) || null;
}

export function currentUser() {
    return profile ? (profile.email || profile.sub) : null;
}

export function login(target) {
    return client.loginWithRedirect({ appState: { target: target || '#/inbox' } });
}

export function logout() {
    return client.logout({ logoutParams: { returnTo: window.location.origin } });
}

async function call(method, path, body) {
    const token = await client.getTokenSilently({ cacheMode: 'cache-only' });
    if (!token) {
        await login(location.hash);
        return new Promise(() => {});
    }

    const headers = { 'Authorization': 'Bearer ' + token };
    const options = { method, headers };

    if (body !== undefined) {
        headers['Content-Type'] = 'application/json';
        options.body = JSON.stringify(body);
    }

    const response = await fetch('/api' + path, options);
    if (!response.ok) {
        throw new Error(`${method} ${path} gaf ${response.status}`);
    }

    const type = response.headers.get('Content-Type') || '';
    return type.includes('application/json') ? response.json() : response.text();
}

export const api = {
    users: () => call('GET', '/users'),
    sent: () => call('GET', '/messages/sent'),
    inbox: (from) => call('GET', '/messages' + (from ? '?from=' + encodeURIComponent(from) : '')),
    search: (q) => call('GET', '/messages/search?q=' + encodeURIComponent(q)),
    message: (id) => call('GET', '/messages/' + id),
    send: (message) => call('POST', '/messages', message),
    remove: (id) => call('DELETE', '/messages/' + id),
    exportJson: () => call('GET', '/messages/export'),
};
