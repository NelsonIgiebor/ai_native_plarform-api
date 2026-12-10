using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Responses.Product
{
    public class GetProductLogoResponse
    {
        public string Brand { get; set; }
        public long? CategoryId { get; set; }
        public string Description { get; set; }
        public long Id { get; set; }
        public string Image1Url { get; set; }
        public string Image2Url { get; set; }
        public string Image3Url { get; set; }
        public string Image4Url { get; set; }
        public string Image5Url { get; set; }
        public bool IsMain { get; set; }
        public string MetaDescription { get; set; }
        public string Metakey { get; set; }
        public string MetaTitle { get; set; }
        public string Name { get; set; }
        public string PermisionCode { get; set; }
        public string ProductCode { get; set; }
        public string Slug { get; set; }
        public int Status { get; set; }
        public string StockCode { get; set; }
        public decimal Stock { get; set; }
        public string GroupCode { get; set; }
        public bool IsDiscounted { get; set; }
        public bool IsFeatured { get; set; }
        public bool IsMuchSale { get; set; }
        public bool IsNew { get; set; }
        public string Barcode { get; set; }
        public bool DocRequired { get; set; }
        public decimal? SaleLimit { get; set; }
        public decimal TaxRate { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public bool IsActive { get; set; }
    }
}
