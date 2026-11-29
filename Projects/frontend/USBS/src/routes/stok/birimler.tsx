// Birimler sayfası. Bu dosya bir kez üretildi ve size aittir: üretilen bileşeni burada sarın ya da değiştirin,
// ör. <BirimSayfasi araclar={<Button label="Dışa aktar" />} />. Bileşenin kendisi her üretimde yenilenir.
import { createFileRoute } from "@tanstack/react-router";
import { BirimSayfasi } from "@/moduller/stok/BirimSayfasi.gen";

export const Route = createFileRoute("/stok/birimler")({ component: () => <BirimSayfasi /> });
