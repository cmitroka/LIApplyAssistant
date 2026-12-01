export const environment = {
  production: true,
  // Empty = same origin (API container also serves the SPA). SWA needs an absolute API URL + HTTPS.
  apiBaseUrl: '',
  // Visible in the browser bundle — treat as a shared SPA secret, or inject at build time.
  apiKey: 'mitrokatest',
};
