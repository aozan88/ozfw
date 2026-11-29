// Ana sayfa. Bu dosya bir kez üretildi ve size aittir.
import { createFileRoute, Link, type LinkProps } from "@tanstack/react-router";
import { menuler } from "@/ozfw/menu.gen";
import { izinVar } from "@/ozfw/oturum.gen";

export const Route = createFileRoute("/")({ component: AnaSayfa });

function AnaSayfa() {
  return (
    <div>
      <h1>Hoş geldiniz</h1>
      <div className="grid">
        {menuler.map((m) => (
          <div key={m.modul} className="col-12 md:col-6 lg:col-4">
            <div className="surface-card border-round p-3 shadow-1">
              <h3 className="mt-0">{m.baslik}</h3>
              {m.ogeler
                .filter((o) => izinVar(o.izin))
                .map((o) => (
                  <div key={o.yol}>
                    <Link to={o.yol as LinkProps["to"]}>{o.baslik}</Link>
                  </div>
                ))}
            </div>
          </div>
        ))}
      </div>
    </div>
  );
}
