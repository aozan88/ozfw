// Stok hareketleri sayfası. Bu dosya bir kez üretildi ve size aittir: üretilen bileşeni burada sarın ya da değiştirin,
// ör. <StokHareketSayfasi araclar={<Button label="Dışa aktar" />} />. Bileşenin kendisi her üretimde yenilenir.
import { createFileRoute } from "@tanstack/react-router";
import { StokHareketSayfasi } from "@/moduller/stok/StokHareketSayfasi.gen";

export const Route = createFileRoute("/stok/hareketler")({ component: () => <StokHareketSayfasi /> });
