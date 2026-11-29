// Stok bakiyeleri sayfası. Bu dosya bir kez üretildi ve size aittir; bileşenin kendisi her üretimde yenilenir.
import { createFileRoute } from "@tanstack/react-router";
import { StokBakiyeSayfasi } from "@/moduller/stok/StokBakiyeSayfasi.gen";

export const Route = createFileRoute("/stok/stok-bakiyeler")({ component: () => <StokBakiyeSayfasi /> });
