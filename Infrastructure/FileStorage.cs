using EventBookingManagementSystem.Infrastructure;

namespace EventBookingManagementSystem.Infrastructure
{
    public static class FileStorage
    {
        private static readonly string[] AllowedExtensions = { ".jpg", ".jpeg", ".png", ".webp" };
        private const long MaxBytes = 5 * 1024 * 1024;

        public static async Task<string> SaveEventBannerAsync(IFormFile? file, IWebHostEnvironment environment)
        {
            if (file is null || file.Length == 0) return "";

            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!AllowedExtensions.Contains(extension))
                throw new ApiException("Banner must be a JPG, PNG or WEBP image.", 400, "INVALID_IMAGE");
            if (file.Length > MaxBytes)
                throw new ApiException("Banner must be smaller than 5 MB.", 400, "IMAGE_TOO_LARGE");

            var folder = Path.Combine(environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot"),
                "images", "events");
            Directory.CreateDirectory(folder);

            var fileName = $"{Guid.NewGuid():N}{extension}";
            var path = Path.Combine(folder, fileName);
            await using var stream = new FileStream(path, FileMode.CreateNew);
            await file.CopyToAsync(stream);
            return "/images/events/" + fileName;
        }
    }
}
