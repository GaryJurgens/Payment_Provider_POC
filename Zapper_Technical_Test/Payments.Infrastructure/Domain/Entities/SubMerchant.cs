namespace Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities
{
    /// <summary>
    ///  The assignment explicitly requires: Zapper merchant identifier,Trading name, City, Region, Country, Merchant Category Code(MCC)
    /// </summary>
    public class SubMerchant
    {

        public Guid SubMerchantId { get; set; }

        public string ZapperMerchantId { get; set; } = "";

        public string TradingName { get; set; } = "";

        public string City { get; set; } = "";

        public string Region { get; set; } = "";

        public string Country { get; set; } = "";

        public string MerchantCategoryCode { get; set; } = "";

        public ICollection<Payment> Payments { get; set; }
            = new List<Payment>();
    }
}
