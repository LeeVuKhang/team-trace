FROM node:24.19.0-alpine AS build
WORKDIR /app

RUN npm install --global pnpm@11.19.0
COPY src/frontend/package.json src/frontend/pnpm-lock.yaml ./
RUN pnpm install --frozen-lockfile

COPY src/frontend .
RUN pnpm build

FROM nginxinc/nginx-unprivileged:1.27-alpine AS final
COPY deploy/nginx/default.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist/teamtrace-web/browser /usr/share/nginx/html
EXPOSE 8080

