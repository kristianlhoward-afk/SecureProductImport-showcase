namespace ImportConsole;

internal class Program
{
    static void Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;  //hanterar åäö
        Console.InputEncoding = System.Text.Encoding.UTF8;

        var menu = new Menu();
        menu.Start();
    }
}