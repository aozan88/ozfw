using OzFw.Modular;

namespace USBS.Modules.Organizasyon.Application
{
    /// <summary>
    /// DepoServisi için elle yazılan kurallar. Bu dosya bir kez oluşturulur, sonra sizindir; üretici dokunmaz.
    /// Örnek:
    /// <code>
    /// partial void KaydetKurallari(Guid? id, DepoKaydet istek, ref Error? hata)
    /// {
    ///     // if (...) hata = Error.Validation("organizasyon.depo.kural", "Açıklama");
    /// }
    /// </code>
    /// </summary>
    internal sealed partial class DepoServisi
    {
    }
}
