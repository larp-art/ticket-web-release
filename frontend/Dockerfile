FROM node:22-alpine AS build
WORKDIR /app
COPY package*.json ./
RUN npm ci --legacy-peer-deps
COPY . .
RUN npm run build

FROM nginx:alpine AS final
COPY --from=build /app/dist /usr/share/nginx/html
COPY nginx.conf /etc/nginx/conf.d/default.conf
# Favicon aus FAVICON_URL beim Container-Start in die index.html einbinden
COPY docker-entrypoint.d/40-favicon.sh /docker-entrypoint.d/40-favicon.sh
RUN chmod +x /docker-entrypoint.d/40-favicon.sh
EXPOSE 80
