namespace MetaPonder.SharpKit.Extensions
{
    /// <summary>
    /// Provides commonly used HTTP status codes for API responses.
    /// </summary>
    public static class StatusCodes
    {
        /// <summary>
        /// Indicates that the requested resource could not be found (404).
        /// </summary>
        public static int Status404NotFound = 404;

        /// <summary>
        /// Indicates an unexpected internal server error (500).
        /// </summary>
        public static int Status500InternalServerError = 500;

        /// <summary>
        /// Indicates that the request contains invalid or malformed data (400).
        /// </summary>
        public static int Status400BadRequest = 400;

        /// <summary>
        /// Indicates that the client has sent too many requests within a given time period (429).
        /// </summary>
        public static int Status429TooManyRequests = 429;

        /// <summary>
        /// Indicates that the request payload exceeds the server's allowed size (413).
        /// </summary>
        public static int Status413PayloadTooLarge = 413;

        /// <summary>
        /// Indicates that the request does not include the required Content-Length header (411).
        /// </summary>
        public static int Status411LengthRequired = 411;
    }
}