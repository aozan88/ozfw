// Malzeme fişleri sayfası. Bu dosya bir kez üretildi ve size aittir: üretilen bileşeni burada sarın ya da değiştirin,
// ör. <MalzemeFisiSayfasi araclar={<Button label="Dışa aktar" />} />. Bileşenin kendisi her üretimde yenilenir.
import { createFileRoute } from "@tanstack/react-router";
import { MalzemeFisiSayfasi } from "@/moduller/stok/MalzemeFisiSayfasi.gen";

export const Route = createFileRoute("/stok/malzeme-fisleri")({ component: () => <MalzemeFisiSayfasi /> });
