// Depolar sayfası. Bu dosya bir kez üretildi ve size aittir: üretilen bileşeni burada sarın ya da değiştirin,
// ör. <DepoSayfasi araclar={<Button label="Dışa aktar" />} />. Bileşenin kendisi her üretimde yenilenir.
import { createFileRoute } from "@tanstack/react-router";
import { DepoSayfasi } from "@/moduller/organizasyon/DepoSayfasi.gen";

export const Route = createFileRoute("/organizasyon/depolar")({ component: () => <DepoSayfasi /> });
