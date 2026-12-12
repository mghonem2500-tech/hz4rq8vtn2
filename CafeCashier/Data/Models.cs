using System;
using System.Collections.Generic;

namespace CafeCashier.Data
{
    public class CafeTable
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Type { get; set; }        // regular | rental
        public string Section { get; set; }
        public int Capacity { get; set; }
        public string CustomerName { get; set; }
        public int SortOrder { get; set; }
        public bool IsActive { get; set; }
        public bool IsRental { get { return string.Equals(Type, "rental", StringComparison.OrdinalIgnoreCase); } }
    }

    public class MenuItem
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public decimal Price { get; set; }
        public string Category { get; set; }
        public int SortOrder { get; set; }
        public bool IsActive { get; set; }
        public decimal Cost { get; set; }
        public bool Quick { get; set; }
    }

    public class OrderLine
    {
        public string Id { get; set; }
        public string TableId { get; set; }
        public string ItemId { get; set; }
        public string ItemName { get; set; }
        public decimal Price { get; set; }
        public decimal Quantity { get; set; }
        public string Notes { get; set; }
        public DateTime CreatedAt { get; set; }
        public string State { get; set; }
        public DateTime? StateAt { get; set; }
        public decimal LineTotal { get { return Price * Quantity; } }
    }

    public class Rental
    {
        public string Id { get; set; }
        public string TableId { get; set; }
        public string RentalType { get; set; }   // 30min | 60min | open
        public DateTime StartTime { get; set; }
        public int DurationSeconds { get; set; }
        public decimal Price { get; set; }
        public decimal Rate30 { get; set; }
        public decimal Rate60 { get; set; }
        public decimal RateOpen { get; set; }
        public string Status { get; set; }
        public string ShiftId { get; set; }
        public string BusinessDate { get; set; }

        public bool IsOpenMode { get { return string.Equals(RentalType, "open", StringComparison.OrdinalIgnoreCase); } }
    }

    public class Shift
    {
        public string ShiftId { get; set; }
        public string CashierName { get; set; }
        public DateTime StartTime { get; set; }
        public DateTime? EndTime { get; set; }
        public decimal StartCash { get; set; }
        public decimal? CountedCash { get; set; }
        public decimal? ExpectedCash { get; set; }
        public string Status { get; set; }
        public string BusinessDate { get; set; }
    }

    public class DrawerMove
    {
        public string Id { get; set; }
        public string ShiftId { get; set; }
        public string Kind { get; set; }   // in | out
        public decimal Amount { get; set; }
        public string Reason { get; set; }
        public DateTime CreatedAt { get; set; }
        public string BusinessDate { get; set; }
    }

    public class SaleLine
    {
        public string Id { get; set; }
        public string InvoiceNo { get; set; }
        public string SaleGroupId { get; set; }
        public string TableId { get; set; }
        public string TableName { get; set; }
        public string ItemName { get; set; }
        public decimal Price { get; set; }
        public decimal Quantity { get; set; }
        public decimal LineTotal { get; set; }
        public string Kind { get; set; }            // item | rental
        public string PaymentMethod { get; set; }   // cash | transfer
        public string CustomerName { get; set; }
        public decimal Discount { get; set; }
        public string BusinessDate { get; set; }
        public DateTime ClosedAt { get; set; }
        public string ShiftId { get; set; }
    }

    public class ShiftTotals
    {
        public decimal SalesTotal { get; set; }
        public decimal CashSales { get; set; }
        public decimal TransferSales { get; set; }
        public decimal DiscountTotal { get; set; }
        public decimal TaxTotal { get; set; }
        public decimal CashIn { get; set; }
        public decimal CashOut { get; set; }
        public int InvoiceCount { get; set; }
        public decimal ExpectedDrawer { get; set; }
        public decimal ItemsTotal { get; set; }
        public decimal RentalTotal { get; set; }
    }

    public class TableStatus
    {
        public CafeTable Table { get; set; }
        public decimal OrdersTotal { get; set; }
        public int OrderCount { get; set; }
        public Rental ActiveRental { get; set; }
        public string CustomerName { get; set; }
        public bool IsOccupied { get { return OrderCount > 0 || ActiveRental != null; } }
    }

    public class ReceiptModel
    {
        public string BusinessName { get; set; }
        public string Title { get; set; }
        public string InvoiceNo { get; set; }
        public DateTime ClosedAt { get; set; }
        public string Cashier { get; set; }
        public string TableName { get; set; }
        public string CustomerName { get; set; }
        public string PaymentMethod { get; set; }
        public string FooterMessage { get; set; }
        public decimal Discount { get; set; }
        public decimal Tax { get; set; }
        public decimal TaxRate { get; set; }
        public List<ReceiptLine> Lines { get; set; }
        public decimal Subtotal { get; set; }
        public decimal Total { get; set; }
        public decimal PaidEarlier { get; set; }
        /// <summary>The parts of a split payment, when the invoice was paid in more than one way.</summary>
        public List<SalePart> Parts { get; set; }
        public bool SummaryOnly { get; set; }

        public ReceiptModel()
        {
            Lines = new List<ReceiptLine>();
            PaymentMethod = "cash";
        }
    }

    public class ReceiptLine
    {
        public string Name { get; set; }
        public decimal Quantity { get; set; }
        public decimal Price { get; set; }
        public decimal Total { get; set; }
        public string Notes { get; set; }
    }
}
