using System.ComponentModel.DataAnnotations;

namespace Acheve.Application.Api.Features.ImageAnalysisCallback
{
    public class ImageAnalysisResult
    {
        [Required]
        public required string Metadata { get; set; }
    }
}
