using GymManagementDAL.Data.Contexts;
using GymManagementDAL.Entities;
using System.Text.Json;

namespace GymManagementDAL.Data.DataSeed
{
    public class GymDataSeeding
    {
        public static bool SeedData(GymDbContext dbContext)
        {
            try
            {
                var changed = false;
                if (!dbContext.Plans.Any())
                {
                    var plans = LoadDataFromJsonFile<Plan>("plans.json");
                    if (plans.Any()) { dbContext.AddRange(plans); changed = true; }
                }

                // Acrescenta modalidades ausentes e preserva categorias históricas.
                var categories = LoadDataFromJsonFile<Category>("categories.json");
                var existingNames = dbContext.Categories
                    .Select(category => category.CategoryName.Trim().ToUpper())
                    .ToHashSet();
                var missingCategories = categories
                    .Where(category => !string.IsNullOrWhiteSpace(category.CategoryName))
                    .Where(category => !existingNames.Contains(category.CategoryName.Trim().ToUpper()))
                    .ToList();

                if (missingCategories.Any())
                {
                    dbContext.Categories.AddRange(missingCategories);
                    changed = true;
                }

                return changed && dbContext.SaveChanges() > 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed Seed {ex}");
                return false;
            }
        }

        private static List<T> LoadDataFromJsonFile<T>(string fileName)
        {
            var filePath = Path.Combine(AppContext.BaseDirectory, "wwwroot", "Files", fileName);
            if (!File.Exists(filePath))
                filePath = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "Files", fileName);
            if (!File.Exists(filePath))
            {
                Console.WriteLine($"Seed file not found: {fileName}");
                return new List<T>();
            }

            var data = File.ReadAllText(filePath);
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            return JsonSerializer.Deserialize<List<T>>(data, options) ?? new List<T>();
        }
    }
}
