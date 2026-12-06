using System;
using System.IO;
using System.Windows.Forms;

namespace hkxPoser
{
    static class Program
    {
        /// <summary>
        /// アプリケーションのメイン エントリ ポイントです。
        /// </summary>
        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // hkxPoser.exe --render ... : off-screen mesh render for hkxposer-cli (no window)
            if (args.Length > 0 && args[0] == "--render")
            {
                // never show the WinForms "unhandled exception" dialog here: nobody is there to click it,
                // and hkxposer-cli would wait forever. Report on stderr and exit non-zero instead.
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => RenderMode.Fail(e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => RenderMode.Fail(e.ExceptionObject as Exception);
                return RenderMode.Run(args);
            }

            Settings settings = Settings.Load(Path.Combine(Application.StartupPath, @"config.xml"));
            //settings.Dump();

            Form1 form1 = new Form1(settings);
            Form2 form2 = new Form2();

            form2.TopLevel = false;
            form2.Location = new System.Drawing.Point(0, 26);
            form1.Controls.Add(form2);
            form2.BringToFront();
            form2.viewer = form1.viewer;

            form1.Show();
            form2.Show();

            // hkxPoser.exe <file.hkx> opens that file
            if (args.Length > 0)
                form1.OpenPath(Path.GetFullPath(args[0]));

            Application.Run(form1);
            return 0;
        }
    }
}
