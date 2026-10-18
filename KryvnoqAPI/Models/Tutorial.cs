using System.ComponentModel.DataAnnotations;

namespace KryvnoqAPI.Models
{
    public class Tutorial
    {
        [Key]
        public int ID { get; set; }

        public string? Title { get; set; }

        public string? Description { get; set; }

        // Detailed step-by-step instructions as free text
        public string? StepByStepInstructions { get; set; }

        // Tags or relational identifiers stored as a comma-separated string
        public string? RelationalTags { get; set; }
    }
}
