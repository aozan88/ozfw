import React from "react";
import ReactDOM from "react-dom/client";
import { createRouter, RouterProvider } from "@tanstack/react-router";
import { QueryClientProvider } from "@tanstack/react-query";
import { PrimeReactProvider } from "primereact/api";
import "primereact/resources/themes/lara-light-indigo/theme.css";
import "primeicons/primeicons.css";
import "primeflex/primeflex.css";
import "./styles.css";
import { routeTree } from "./routeTree.gen";
import { gelistirmeOturumu } from "@/ozfw/oturum.gen";
import { yeniQueryClient } from "@/ozfw/sorgu.gen";
import { turkceYerelAyar } from "@/ozfw/yerel.gen";

turkceYerelAyar();
// Geliştirmede token yoksa Development host'undan alınır (üretim derlemesinde etkisiz)
void gelistirmeOturumu();
const queryClient = yeniQueryClient();
const router = createRouter({ routeTree, defaultPreload: "intent" });

declare module "@tanstack/react-router" {
  interface Register {
    router: typeof router;
  }
}

ReactDOM.createRoot(document.getElementById("app")!).render(
  <React.StrictMode>
    <QueryClientProvider client={queryClient}>
      <PrimeReactProvider value={{ locale: "tr", ripple: false }}>
        <RouterProvider router={router} />
      </PrimeReactProvider>
    </QueryClientProvider>
  </React.StrictMode>,
);
