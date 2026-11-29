// Giriş sayfası (/giris). Bu dosya bir kez üretildi ve size aittir.
import { createFileRoute, useNavigate } from "@tanstack/react-router";
import { GirisSayfasi } from "@/ozfw/giris.gen";

export const Route = createFileRoute("/giris")({ component: Giris });

function Giris() {
  const navigate = useNavigate();
  return <GirisSayfasi sonra={() => void navigate({ to: "/" })} />;
}
