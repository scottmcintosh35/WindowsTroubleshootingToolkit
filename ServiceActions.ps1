function Restart-WithDependents($name) {
    $root=Get-Service -Name $name -ErrorAction Stop
    $order=New-Object System.Collections.ArrayList
    $seen=@{}
    function Visit-Service($service){
        if($seen[$service.Name]){return}
        $seen[$service.Name]=$true
        foreach($child in $service.DependentServices){
            if($child.Status -eq 'Running'){Visit-Service $child}
        }
        if($service.Name -ne $root.Name){[void]$order.Add($service)}
    }
    Visit-Service $root
    try {
        foreach($child in $order){
            "Stopping dependent service $($child.Name)"
            Stop-Service -InputObject $child -ErrorAction Stop
        }
        Restart-Service -InputObject $root -ErrorAction Stop
    } finally {
        $failed=@()
        $order.Reverse()
        foreach($svc in @($root)+$order.ToArray()){
            try {
                $current=Get-Service -Name $svc.Name -ErrorAction Stop
                if($current.Status -ne 'Running'){Start-Service -InputObject $current -ErrorAction Stop}
                $current.WaitForStatus('Running',[TimeSpan]::FromSeconds(20))
                "$($svc.Name) verified running"
            }catch{
                $failed+=$svc.Name
                "Could not verify $($svc.Name): $_"
            }
        }
        if($failed.Count){throw "Services not restored: $($failed -join ', ')"}
    }
}

function Get-LocalQueue {
    $q=@(Get-Printer | Where-Object { $_.Name -eq $env:WTK_printer -and $_.Type -eq 'Local' })
    if($q.Count -ne 1){throw 'Choose one local queue. Remote server queues cannot be cleared here.'}
    $q[0]
}

function Clear-LocalQueue {
    $jobs=@(Get-PrintJob -PrinterObject (Get-LocalQueue))
    if(!$jobs.Count){'The queue is empty. No service restart needed.';return}
    foreach($job in $jobs){
        try{Remove-PrintJob -InputObject $job -Confirm:$false -ErrorAction Stop}
        catch{"Removal failed for job $($job.ID): $_"}
    }
    $restartError=$null
    try{Restart-WithDependents Spooler}
    catch{$restartError=$_;"Service restart failed: $_"}
    # Reacquire the queue even when service restoration reported an error.
    $remaining=@(Get-PrintJob -PrinterObject (Get-LocalQueue) -ErrorAction Stop)
    if($remaining.Count){throw "Remaining jobs on $env:WTK_printer - $($remaining.ID -join ', ')"}
    'Queue verified empty.'
    if($restartError){throw $restartError}
}
