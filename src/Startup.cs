using System;
using System.Reflection;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;

namespace BubbleBar
{
    /// <summary>
    /// Starts the bar when the user signs in. A sign-in task does the work, because Windows opens the programs in its
    /// ordinary startup list one after another and can take minutes to reach the last one. The ordinary entry stays
    /// as a backup: if the bar is already running, the second copy closes itself.
    /// </summary>
    static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "BubbleBar", TaskName = "Bubble bar";
        static readonly string exe = Assembly.GetExecutingAssembly().Location;

        public static void Apply(bool on)
        {
            ApplyEntry(on);
            try { ApplyTask(on); }
            catch (Exception) { }   // tasks can be blocked by a policy; the ordinary entry still starts the bar, only later
        }

        static void ApplyEntry(bool on)
        {
            var command = "\"" + exe + "\"";
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                var now = k.GetValue(Name) as string;
                if (on && now != command) k.SetValue(Name, command);
                else if (!on && now == command) k.DeleteValue(Name, false);
            }
        }

        static void ApplyTask(bool on)
        {
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            service.Connect();
            dynamic folder = service.GetFolder("\\");
            string current = null;
            foreach (dynamic t in folder.GetTasks(0))
                if ((string)t.Name == TaskName) current = (string)t.Definition.Actions.Item(1).Path;
            bool ours = string.Equals(current, exe, StringComparison.OrdinalIgnoreCase);
            if (on && !ours) folder.RegisterTask(TaskName, Xml(), 6 /* create or update */, null, null, 3 /* only while signed in */, null);
            else if (!on && ours) folder.DeleteTask(TaskName, 0);   // never removes the task of another copy
        }

        static string Xml()
        {
            var user = WindowsIdentity.GetCurrent().User.Value;
            // Priority 4 is normal speed (tasks default to slow), and PT0S means Windows never stops the bar for running long.
            return @"<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo><Description>Opens the bubble bar as soon as you sign in.</Description></RegistrationInfo>
  <Triggers><LogonTrigger><UserId>" + user + @"</UserId></LogonTrigger></Triggers>
  <Principals><Principal id=""Author""><UserId>" + user + @"</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>4</Priority>
  </Settings>
  <Actions Context=""Author""><Exec><Command>" + SecurityElement.Escape(exe) + @"</Command></Exec></Actions>
</Task>";
        }
    }
}
