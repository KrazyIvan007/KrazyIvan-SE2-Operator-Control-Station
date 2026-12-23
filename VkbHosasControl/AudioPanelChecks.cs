using System.IO;
using Ocs.Audio;

namespace VkbHosasControl;
internal partial class AudioPanel
{
    internal void CheckAudio(string temp, Action render)
    {
        var events = new Ocs.Flight.ObstacleCallouts();
        Ocs.Flight.DetourCue Check(long time,bool turn,bool hostile=false,double along=100) =>
            events.Update(time,turn,turn,hostile,100,along);
        if (Check(0,true)!=Ocs.Flight.DetourCue.Routing || Check(500,true)!=0 ||
            Check(900,false,along:30)!=0 || Check(2000,false)!=0 || Check(2500,true)!=0 ||
            Check(2600,false)!=0 || Check(3700,false)!=0 || Check(19999,false)!=0 ||
            Check(20000,false)!=Ocs.Flight.DetourCue.Rejoined || Check(22000,true)!=0 ||
            Check(39999,true)!=0 || Check(40000,true)!=Ocs.Flight.DetourCue.Routing ||
            Check(40500,true,true)!=0 || Check(41000,false)!=0 || Check(60000,false)!=0 ||
            Check(62000,true,true)!=0 || events.Update(62300,false,true,false,100,100)!=0)
            throw new InvalidDataException("Obstacle callout sequencing failed.");
        root = Path.Combine(temp,"Audio");
        Directory.CreateDirectory(root);
        Caption.Text = "Flight profile  ·  Choose a built-in alert or use your own audio.";
        var path = Path.Combine(temp, "Approach.wav");
        using (var writer = new BinaryWriter(File.Create(path)))
        {
            writer.Write("RIFF"u8); writer.Write(164); writer.Write("WAVEfmt "u8);
            writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(8000); writer.Write(16000);
            writer.Write((short)2); writer.Write((short)16); writer.Write("data"u8); writer.Write(128); writer.Write(new byte[128]);
        }
        var clip = AudioLibrary.Import(root,path,null);
        Remember(clip);
        Remember(AudioLibrary.Import(root,path,null));
        if (library.Clips.Count != 1 || AudioLibrary.ManagedPath(root,"../Approach.wav") != null)
            throw new InvalidDataException("Clip validation failed.");
        Folders();
        string key = "world/18/1,3,6";
        bool requested = false;
        Speaker bridge = new("b",key,"Bridge announcements",null,false,null);
        Speaker other = new("c","world/18/3,7,9","Hangar deck",null,false,null);
        void Sent(Speaker s, bool play) => requested = s.Id == bridge.Id && play;
        Refresh([bridge,other],true,false,Sent);
        Speakers.SelectedIndex = 0;
        if (Clips.Items.Count != 8 || Voice.Items.Count != 5 || RemoveButton.IsEnabled ||
            BuiltInAudio.All.Select(x => x.Clip.File).Distinct().Count() != 40)
            throw new InvalidDataException("Missing or editable built-in recording.");
        foreach (var cue in BuiltInAudio.All)
        {
            var prepared = cue.Prepare(root);
            if (!File.Exists(AudioLibrary.ManagedPath(root,prepared.File)) || !prepared.Name.Contains(cue.Voice))
                throw new InvalidDataException("Built-in audio was not cached.");
        }
        Clips.SelectedIndex = 1;
        Voice.SelectedIndex = 1;
        if (Selection?.BuiltIn is not { Event:CrewEvent.Arrival, Voice:"Crew · Male" } arrival)
            throw new InvalidDataException("Switching voices should preserve the event.");
        Assign(this,null!);
        if (AudioLibrary.Load(root).Assignments[key].File != arrival.Clip.File || library.Clips.Count != 1)
            throw new InvalidDataException("Built-in assignment polluted the custom library.");
        Refresh([bridge with { File=arrival.Clip.File },other],true,false,Sent);
        if (!PlayButton.IsEnabled) throw new InvalidDataException("Built-in preview unavailable after sync.");
        render();
        Folder.SelectedIndex = 1;
        Assign(this,null!);
        if (!AudioLibrary.Load(root).Assignments.TryGetValue(key,out var saved) || saved != clip || PlayButton.IsEnabled)
            throw new InvalidDataException("Incorrect local binding or playback before sync.");
        Refresh([bridge with { Name="Bridge speaker", File=clip.File },other],true,false,Sent);
        if (!PlayButton.IsEnabled) throw new InvalidDataException("Playback unavailable after sync.");
        Play(this,null!);
        if (!requested) throw new InvalidDataException("Wrong playback target.");
        Message("Assigned Approach.wav to Bridge speaker.");
        Clear(this,null!);
        if (AudioLibrary.Load(root).Assignments.Count != 0 || !File.Exists(path))
            throw new InvalidDataException("Unassign failed.");
        // Exercise playlist replacement without modifying a live SE2 block.
        AudioPlaylist original = new(["Engine","Chime"],true);
        AudioPlaylist empty = new([],false);
        string state = System.Text.Json.JsonSerializer.Serialize(original);
        AudioChange assign = new("test",key,null,clip,true,false);
        if (assign.Accepts(state,original,false) || assign.Accepts(state,empty,false) ||
            assign.Accepts(System.Text.Json.JsonSerializer.Serialize(empty),empty,true))
            throw new InvalidDataException("Unconfirmed SE2 replacement.");
        assign = assign with {Overwrite=true};
        if (!assign.Accepts(state,original,true) || assign.Accepts(state,new(["Chime"],true),true))
            throw new InvalidDataException("Changed SE2 playlist not detected.");
        var test = new AudioLibrary();
        test.Change(assign,original);
        test.Change(assign with { Clip=arrival.Clip, Remember=false },empty);
        test.Save(root);
        test = AudioLibrary.Load(root);
        var remove = assign with {Clip=null};
        if (test.Change(remove,empty) is not { Looping:true } previous ||
            !previous.Events.SequenceEqual(original.Events) || test.Assignments.Count != 0)
            throw new InvalidDataException("Unassign lost the original SE2 playlist.");
        test.Change(assign,original);
        if (test.Change(remove,new(["New selection"],false)) != null || test.Replaced.Count != 0)
            throw new InvalidDataException("Unassign would replace a newer SE2 playlist.");
        test.Save(root);
        Refresh([],false,false,Sent);
        if (AssignButton.IsEnabled || PlayButton.IsEnabled) throw new InvalidDataException("Stale speaker action.");
    }
}
