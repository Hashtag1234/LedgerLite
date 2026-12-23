FROM node:20-alpine AS build
WORKDIR /app

COPY LedgerLite.Client/package.json LedgerLite.Client/package-lock.json ./
RUN npm ci

COPY LedgerLite.Client/ .
RUN npm run build

FROM nginx:1.27-alpine AS runtime
COPY LedgerLite.Client/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist/LedgerLite.Client/browser /usr/share/nginx/html

EXPOSE 80
