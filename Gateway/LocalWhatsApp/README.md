# YASIN_WORKSHOP Local WhatsApp Gateway

This gateway is an independent `whatsapp-web.js` + `LocalAuth` transport bound only to `127.0.0.1:5201`.

## Session storage

On Windows, session data is stored below:

`%LOCALAPPDATA%\YASIN_WORKSHOP\LocalWhatsAppGateway`

This directory is never shared with another workspace.

## Commands

- Install: `npm ci`
- Build/syntax check: `npm run build`
- Focused tests: `npm test`
- Start gateway: `npm start`
- Owner session actions: `node src/owner.mjs status|link|disconnect|reconnect|logout|replace`

The gateway uses no real recipient by default. Do not run a live send without explicit owner authorization.
