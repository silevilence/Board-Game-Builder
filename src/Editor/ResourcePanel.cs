using Avalonia.Controls;
using System.Text.Json.Nodes;

namespace BoardGame.Editor;

public sealed class ResourcePanel : UserControl
{
    public ResourcePanel(EditorPluginScope scope)
    {
        var tree=new TreeView();
        Content=tree;
        var documents=scope.Service<DocumentWorkspace>("documents");
        var nodes=new Dictionary<(string,string),TreeViewItem>();
        void SyncSelection()
        {
            if(documents.Selection is {} selected && nodes.TryGetValue(selected,out var node))
                tree.SelectedItem=node;
        }
        void Refresh()
        {
            var doc=documents.Current;
            if(doc==null){tree.Items.Clear();nodes.Clear();return;}
            var board=doc.SupportsAuthorCapability(BoardGame.Authoring.GameAuthorFormats.BoardModel);
            Update("模块文件",doc.Paths.Select(p=>(p,(string?)null)),null);
            foreach(var (key,title) in new[]{("resources","资源"),("entities","实体"),("prototypes","原型")})
            {
                IEnumerable<(string,string?)> rows=board ? doc.Configuration[key] switch
                {
                    JsonArray array=>array.Select(item=>item!["id"]!.GetValue<string>()).Select(id=>(id,(string?)id)),
                    JsonObject map=>map.Select(item=>(item.Key+" → "+item.Value,(string?)null)),
                    _=>[]
                } : [];
                Update(title,rows,key);
            }
            SyncSelection();
        }
        void Update(string title,IEnumerable<(string Label,string? Id)> values,string? key)
        {
            var group=tree.Items.OfType<TreeViewItem>().FirstOrDefault(x=>Equals(x.Header,title));
            var rows=values.ToArray();
            if(group==null)
            {
                if(rows.Length==0)return;
                group=new TreeViewItem {Header=title,IsExpanded=true};
                tree.Items.Add(group);
            }
            if(group.Items.OfType<TreeViewItem>().Select(x=>x.Header).SequenceEqual(rows.Select(x=>x.Label)))return;
            foreach(var old in group.Items.OfType<TreeViewItem>())
                if(old.Tag is ValueTuple<string,string> tag)nodes.Remove(tag);
            group.Items.Clear();
            foreach(var (label,id) in rows)
            {
                var node=new TreeViewItem {Header=label};
                if(key!=null && id!=null){node.Tag=(key,id);nodes[(key,id)]=node;}
                group.Items.Add(node);
            }
            if(rows.Length==0)tree.Items.Remove(group);
        }
        tree.SelectionChanged+=(_,_)=>{
            if(tree.SelectedItem is TreeViewItem {Tag:ValueTuple<string,string> selected})documents.Select(selected.Item1,selected.Item2);
        };
        documents.SelectionChanged+=SyncSelection;
        scope.Own(new Cleanup(()=>documents.SelectionChanged-=SyncSelection));
        scope.OnDocumentChanged(Refresh);Refresh();
    }
}
