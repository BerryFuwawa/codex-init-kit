using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace CodexKit {
public partial class MainWindow {
    CancellationTokenSource modelRefresh;
    ModelCatalog pendingModels;

    void CancelModelRefresh(){
        pendingModels=null;
        if(modelRefresh==null)return;
        var previous=modelRefresh;
        modelRefresh=null;
        previous.Cancel();
    }

    async void RefreshModelsInBackground(){
        if(preview||!IsLoaded||busy||wizard!=0||modelSettingsError.Length>0)return;
        CancelModelRefresh();
        var standalone=cliStandalone.IsChecked==true;
        if(!standalone&&cliNative.IsChecked!=true)return;
        var current=status;
        using(var request=new CancellationTokenSource(TimeSpan.FromSeconds(8))){
            modelRefresh=request;
            var next=await Task.Run(()=>ModelListClient.Load(current,standalone,request.Token));
            if(modelRefresh!=request)return;
            modelRefresh=null;
            if(busy||wizard!=0||!IsLoaded)return;
            pendingModels=next;
            ApplyPendingModels();
        }
    }

    void ApplyPendingModels(){
        if(pendingModels==null||parentModel.IsDropDownOpen||childModel.IsDropDownOpen||parentEffort.IsDropDownOpen||childEffort.IsDropDownOpen)return;
        var next=pendingModels;
        pendingModels=null;
        if(!busy&&wizard==0)ApplyModelCatalog(next);
    }

    internal void ApplyModelCatalog(ModelCatalog next){
        var parent=parentModel.SelectedItem as string;
        var child=childModel.SelectedItem as string;
        var effort=parentEffort.SelectedItem as string;
        var childLevel=childEffort.SelectedItem as string;
        if(parent!=null&&effort!=null)next.IncludeCurrent(parent,effort);
        if(child!=null&&childLevel!=null&&!AutoAssign)next.IncludeCurrent(child,childLevel);
        modelCatalog=next;
        parentModel.ItemTemplate=childModel.ItemTemplate=LabelTemplate(new ModelLabels(modelCatalog));
        RefreshModelChoices(true);
        if(childModel.SelectedItem==null&&subagents.IsChecked!=true)childModel.SelectedItem=AutoAssignLabel;
        UpdateModelInputs();
        if(parentModel.SelectedItem!=null&&effort!=null)parentEffort.SelectedItem=effort;
        if(!AutoAssign&&childModel.SelectedItem!=null&&childLevel!=null)childEffort.SelectedItem=childLevel;
        if(parentModel.SelectedItem==null||childModel.SelectedItem==null)
            modelCheck.Text=next.Source+"\n原选型号已隐藏，请重新选择模型。";
    }
}
}
