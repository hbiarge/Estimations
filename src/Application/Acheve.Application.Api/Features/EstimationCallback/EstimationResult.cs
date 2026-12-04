using System.ComponentModel.DataAnnotations;

namespace Acheve.Application.Api.Features.EstimationCallback
{
    public class EstimationResult
    {
        [Required]
        public required string Estimation { get; set; }
    }
}
