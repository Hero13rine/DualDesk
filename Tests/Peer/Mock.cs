static class Mock {
    static void Main() {
        Agent.Main(["--test","build/request.txt"]);
        for(int i=0;i<60;i++){
            Thread.Sleep(150);
            try {Agent.Connect("build/test"); return;}
            catch(AggregateException) { }
        }
        Environment.Exit(1);
    }
}
