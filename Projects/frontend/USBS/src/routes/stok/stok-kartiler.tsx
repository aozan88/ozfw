// Stok kartları sayfası. Bu dosya bir kez üretildi ve size aittir: üretilen bileşeni burada sarın ya da değiştirin,
// ör. <StokKartiSayfasi araclar={<Button label="Dışa aktar" />} />. Bileşenin kendisi her üretimde yenilenir.
import { createFileRoute } from "@tanstack/react-router";
import { StokKartiSayfasi } from "@/moduller/stok/StokKartiSayfasi.gen";

export const Route = createFileRoute("/stok/stok-kartiler")({ component: () => <StokKartiSayfasi /> });
