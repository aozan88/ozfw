// PrimeReact Türkçe yerel ayarı (takvim, filtre, boş tablo metinleri).
import { addLocale, locale } from "primereact/api";

export function turkceYerelAyar(): void {
  addLocale("tr", {
    firstDayOfWeek: 1,
    dayNames: ["Pazar", "Pazartesi", "Salı", "Çarşamba", "Perşembe", "Cuma", "Cumartesi"],
    dayNamesShort: ["Paz", "Pzt", "Sal", "Çar", "Per", "Cum", "Cmt"],
    dayNamesMin: ["Pz", "Pt", "Sa", "Ça", "Pe", "Cu", "Ct"],
    monthNames: ["Ocak", "Şubat", "Mart", "Nisan", "Mayıs", "Haziran", "Temmuz", "Ağustos", "Eylül", "Ekim", "Kasım", "Aralık"],
    monthNamesShort: ["Oca", "Şub", "Mar", "Nis", "May", "Haz", "Tem", "Ağu", "Eyl", "Eki", "Kas", "Ara"],
    today: "Bugün",
    clear: "Temizle",
    weekHeader: "Hf",
    dateFormat: "dd.mm.yy",
    emptyMessage: "Kayıt bulunamadı",
    emptyFilterMessage: "Sonuç yok",
    accept: "Evet",
    reject: "Hayır",
    choose: "Seç",
    cancel: "Vazgeç",
  });
  locale("tr");
}
