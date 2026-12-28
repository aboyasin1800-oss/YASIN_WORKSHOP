FROM node:24.21.0-bookworm-slim AS runtime

RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        ca-certificates \
        chromium \
        fonts-liberation \
        fonts-noto-color-emoji \
        gosu \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app

COPY Gateway/LocalWhatsApp/package.json Gateway/LocalWhatsApp/package-lock.json ./
ENV PUPPETEER_SKIP_DOWNLOAD=true
RUN npm ci --omit=dev

COPY Gateway/LocalWhatsApp/src ./src
COPY Gateway/LocalWhatsApp/scripts ./scripts
COPY Gateway/LocalWhatsApp/README.md ./README.md

COPY deploy/hetzner/gateway-entrypoint.sh /gateway-entrypoint.sh
RUN chmod 0755 /gateway-entrypoint.sh

ENV YASIN_WORKSHOP_LOCAL_GATEWAY_PORT=5201 \
    YASIN_WORKSHOP_LOCAL_WHATSAPP_DATA_DIRECTORY=/var/lib/yasin-workshop/whatsapp \
    YASIN_WORKSHOP_LOCAL_BROWSER_CACHE_DIRECTORY=/var/lib/yasin-workshop/whatsapp-browser-cache \
    YASIN_WORKSHOP_LOCAL_CHROMIUM_EXECUTABLE_PATH=/usr/bin/chromium

EXPOSE 5201

ENTRYPOINT ["/gateway-entrypoint.sh"]
CMD ["node", "src/server.mjs"]
