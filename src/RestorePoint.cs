using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Path = System.IO.Path;
using ShapePath = System.Windows.Shapes.Path;

internal sealed partial class Xopt
{
    private TextBlock restoreState;
    private Button restoreButton;
    private bool restoreInProgress;
    private void BuildRestoreControls()
    {
        var card=new StackPanel();
        card.Children.Add(Label("Windows System Restore",18,Ink));
        card.Children.Add(Label("Xopt checks automatically when started as administrator. Windows can reuse a restore point from the last 24 hours.",13,Subtle));
        restoreState=Label(admin?"Ready to check.":"Automatic creation requires administrator access.",14,Mint);
        restoreState.Margin=new Thickness(0,10,0,8);card.Children.Add(restoreState);
        restoreButton=new Button{Content=admin?"Create now":"Open as administrator",HorizontalAlignment=HorizontalAlignment.Left};
        restoreButton.Click+=async delegate{if(admin)await CreateRestorePoint();else Relaunch();};card.Children.Add(restoreButton);
        Get<StackPanel>("RestoreControls").Children.Add(Card(card));
    }
    private async Task CreateRestorePoint()
    {
        if(restoreInProgress)return;
        restoreInProgress=true;restoreButton.IsEnabled=false;
        restoreState.Text="Checking System Restore…";
        try{
            string result=await Task.Run(()=>CheckRestorePoint());
            int separator=result.IndexOf('|');
            string value=separator<0?result:result.Substring(separator+1);
            if(result.StartsWith("CREATED|",StringComparison.Ordinal))restoreState.Text="Xopt restore point created. Windows ID "+value;
            else if(result.StartsWith("RECENT|",StringComparison.Ordinal))restoreState.Text="A restore point already exists from the last 24 hours. Windows ID "+value;
            else restoreState.Text="Windows did not confirm a restore point. "+value;
        }catch(Exception error){restoreState.Text=error.Message;}
        finally{
            restoreInProgress=false;restoreButton.IsEnabled=true;
        }
    }
    private static string CheckRestorePoint()
    {
        const string command="$ErrorActionPreference='Stop'; $WarningPreference='SilentlyContinue'; try { "+
            "$before=Get-ComputerRestorePoint | Sort-Object SequenceNumber -Descending | Select-Object -First 1; "+
            "if($before -and [System.Management.ManagementDateTimeConverter]::ToDateTime($before.CreationTime) -gt (Get-Date).AddHours(-24)){Write-Output ('RECENT|'+$before.SequenceNumber); exit}; "+
            "Checkpoint-Computer -Description 'Xopt' -RestorePointType MODIFY_SETTINGS | Out-Null; "+
            "$after=Get-ComputerRestorePoint | Sort-Object SequenceNumber -Descending | Select-Object -First 1; "+
            "if($after -and (!$before -or $after.SequenceNumber -gt $before.SequenceNumber) -and $after.Description -eq 'Xopt'){Write-Output ('CREATED|'+$after.SequenceNumber)}else{Write-Output 'ERROR|System Restore did not return a new Xopt checkpoint.'} "+
            "} catch {Write-Output ('ERROR|'+$_.Exception.Message)}";
        string encoded=Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(command));
        using(var process=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
            "-NoProfile -NonInteractive -EncodedCommand "+encoded){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true})){
            var output=process.StandardOutput.ReadToEndAsync();
            if(!process.WaitForExit(90000))throw new TimeoutException("Windows is still processing the request.");
            return output.GetAwaiter().GetResult().Trim();
        }
    }
}
