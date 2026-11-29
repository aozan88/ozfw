/// <reference types="vitest/config" />
import path from "node:path";
import react from "@vitejs/plugin-react";
import { tanstackRouter } from "@tanstack/router-plugin/vite";
import { defineConfig } from "vite";

// Geliştirmede /api istekleri backend'e yönlendirilir (CORS gerekmez). Adres: OZFW_API ortam değişkeni.
const backend = process.env.OZFW_API ?? "http://localhost:5000";

export default defineConfig({
  // Router eklentisi React eklentisinden önce gelmeli (src/routes altındaki dosyalardan routeTree.gen.ts üretir).
  plugins: [tanstackRouter({ target: "react", autoCodeSplitting: true }), react()],
  resolve: {
    alias: { "@": path.resolve(import.meta.dirname, "./src") },
  },
  server: { port: 5180, proxy: { "/api": { target: backend, changeOrigin: true } } },
  build: { chunkSizeWarningLimit: 800 },
  test: {
    environment: "jsdom",
    setupFiles: ["./src/test-kurulum.ts"],
    include: ["src/**/*.test.{ts,tsx}"],
    globals: true,
    css: false,
  },
});
