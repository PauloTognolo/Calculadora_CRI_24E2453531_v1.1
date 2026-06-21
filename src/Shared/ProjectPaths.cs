public static class ProjectPaths
{
    public static string GetProjectRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (dir.GetFiles("*.sln").Length > 0)
                return dir.FullName;

            dir = dir.Parent;
        }

        dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var dataDir = Path.Combine(dir.FullName, "Data");
            if (Directory.Exists(dataDir) &&
                File.Exists(Path.Combine(dataDir, "ipca_seed.csv")))
                return dir.FullName;

            dir = dir.Parent;
        }

        return AppContext.BaseDirectory;
    }

    public static string GetDataDirectory()
    {
        var root = GetProjectRoot();
        var projectData = Path.Combine(root, "src", "CriCalculator", "Data");
        return Directory.Exists(projectData)
            ? projectData
            : Path.Combine(root, "Data");
    }

    public static string GetWebRootDirectory()
    {
        var root = GetProjectRoot();
        var projectWebRoot = Path.Combine(root, "src", "CriCalculator", "wwwroot");
        return Directory.Exists(projectWebRoot)
            ? projectWebRoot
            : root;
    }
}
