namespace TileDesk;
internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        bool test=args.FirstOrDefault()=="--check";
        try {
            var app=new Application();
            var window=new MainWindow();
            if(test){
                window.Verify(args.Length>1?args[1]:null);
                return 0;
            }
            window.LoadMap(args.FirstOrDefault()??MainWindow.OriginalFile);
            window.WindowState=WindowState.Maximized;
            return app.Run(window);
        } catch(Exception ex) {
            if(test){Console.Error.WriteLine(ex);return 1;}
            MessageBox.Show(ex.Message,"NEX 地形编辑器启动失败",MessageBoxButton.OK,MessageBoxImage.Error);
            return 1;
        }
    }
}