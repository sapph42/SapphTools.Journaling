namespace SapphTools.Journaling; 
public static class Program {
    private const string appName = "SapphTools.SecureJournal";

    private static Mutex mutex;
    private static bool isNewInstance;

    static Program() {
        mutex = new(true, appName, out isNewInstance);
    }

    [STAThread]
    public static void Main() {
        if (!isNewInstance) {
            return;
        }
        
        App app = new();
        app.InitializeComponent();
        app.Run();
    }
}
