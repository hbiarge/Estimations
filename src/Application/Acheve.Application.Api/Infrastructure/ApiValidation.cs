namespace Acheve.Application.Api.Infrastructure
{
    public static class ApiValidation
    {
        /// <summary>
        /// Checks the data annotations on the request models and answers 400 when they fail.
        /// The validators are generated for the assembly that calls AddValidation, so it is called here,
        /// where the tests can use them too.
        /// </summary>
        public static IServiceCollection AddApiValidation(this IServiceCollection services) =>
            services.AddValidation();
    }
}
