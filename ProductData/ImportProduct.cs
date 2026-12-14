using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace ProductData;

// Produktens väg genom väntrummet: Ny → Godkänd/Avvisad → Importerad (eller Fel)
public enum ProductStatus { New, Approved, Rejected, Imported, Error }

public class ImportProduct
{
    public int Id { get; set; }

    // Samma gränser som import-API:ets validering – fel upptäcks redan här
    [MaxLength(64)] public string Model { get; set; } = "";
    [MaxLength(200)] public string NameSv { get; set; } = "";
    [MaxLength(200)] public string NameEn { get; set; } = "";
    public string DescriptionSv { get; set; } = "";
    public string DescriptionEn { get; set; } = "";
    [MaxLength(160)] public string MetaDescriptionSv { get; set; } = "";
    [MaxLength(160)] public string MetaDescriptionEn { get; set; } = "";

    [Precision(10, 2)] public decimal PriceInclVat { get; set; }

    // Leverantörens pris (inköp, text som på sidan) – försäljningspriset inkl. moms sätts vid godkännandet
    [MaxLength(50)] public string SupplierPrice { get; set; } = "";


    public int Quantity { get; set; }

    public ProductStatus Status { get; set; } = ProductStatus.New;

    // Spårbarhet (Repudiation): när hämtades, vem granskade och när, när importerades
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? ReviewedAt { get; set; }
    [MaxLength(100)] public string? ReviewedBy { get; set; }
    public DateTime? ImportedAt { get; set; }
    public int? OpenCartProductId { get; set; }
    [MaxLength(500)] public string? LastError { get; set; }
}