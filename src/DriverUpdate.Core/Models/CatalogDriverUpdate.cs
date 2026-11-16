using System;

namespace DriverUpdate.Core.Models
{
    public class CatalogDriverUpdate
    {
        public string Title { get; set; }
        public string Company { get; set; }
        public string Version { get; set; }
        public DateTime? Date { get; set; }
        public string Size { get; set; }
        public string Classification { get; set; }
        public string SupportedProducts { get; set; }
        public string UpdateId { get; set; }
        public string DownloadUrl { get; set; }

        public override string ToString()
        {
            return $"{Title} (v{Version} - {Date:dd/MM/yyyy})";
        }
    }
}
