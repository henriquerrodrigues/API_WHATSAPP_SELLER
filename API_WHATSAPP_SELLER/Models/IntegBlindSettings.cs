namespace API_WHATSAPP_SELLER.Models
{
    public class IntegBlindSettings
    {
        public string Url { get; set; } = string.Empty;
        public string Secret { get; set; } = string.Empty;

        public bool EhValido() =>
            Uri.TryCreate(Url, UriKind.Absolute, out _) && !string.IsNullOrWhiteSpace(Secret);
    }

    public class EventoBotSettings
    {
        public int IntervaloSegundos { get; set; } = 5;
    }
}
