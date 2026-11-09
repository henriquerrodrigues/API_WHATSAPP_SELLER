namespace API_WHATSAPP_SELLER.Models
{
    public class PedidoResumo
    {
        public int PED_CODIGO { get; set; }
        public DateTime PED_DATA_PEDIDO { get; set; }
        public string? PED_STATUS { get; set; }
        public string? PED_BLING_SITUACAO { get; set; }
        public string PED_TIPO { get; set; } = "normal";
    }
}
