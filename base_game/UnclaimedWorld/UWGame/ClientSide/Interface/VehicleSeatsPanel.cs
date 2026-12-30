using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using UWGame.SimSide;
using UWGame.SimSide.AI;
using UWGame.SimSide.AI.Activities;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Entities.Containers.Components;
using UWGame.SimSide.Vehicles;
using WindowSystem;

namespace UWGame.ClientSide.Interface;

// NEW: the side panel lists every seat and cargo slot of a selected vehicle, taken or not.
public class VehicleSeatsPanel
{
    public class SeatInfo
    {
        public string Name;

        public string Tooltip;

        /// <summary>Who sits there, or null.</summary>
        public Entity Occupant;

        /// <summary>Who has claimed the empty seat or is bringing its cargo, or null.</summary>
        public Entity Expected;

        /// <summary>Shown when nobody sits there.</summary>
        public string Status;

        /// <summary>Used and total cargo bulk, or null for a slot that takes no cargo.</summary>
        public string Cargo;
    }

    private const int PanelSortOrder = 0;

    private const int RowHeight = 38;

    private const int RowMargin = 8;

    private const int FirstLineY = 1;

    private const int SecondLineY = 19;

    private const int LinkGap = 4;

    private const int TooltipWidth = 220;

    private readonly Grid outerGrid;

    private readonly CollapsablePanel panel;

    private readonly Grid grid;

    private EntityID? shownVehicle;

    public VehicleSeatsPanel(Grid outerGrid)
    {
        this.outerGrid = outerGrid;
        RosterPanel.AddCollapsablePanelAndGridNotFixed(The.InGameUI.gui, outerGrid, UWGame.Locale.Text("SEATS AND CARGO"), out panel, out grid, Grid.SelectabilityOptions.None);
        panel.OrderByTag1 = PanelSortOrder;
        panel.IsExpanded = true;
        grid.RowSpacing = 1;
    }

    /// <returns>True if the entity is a vehicle whose slots are now listed.</returns>
    public bool Populate(IKnownEntityData entityData)
    {
        // A remembered vehicle has no live seats to show.
        VehicleContainer vehicle = (entityData as Entity)?.Contains as VehicleContainer;
        bool hasSlots = vehicle?.Slots != null && vehicle.Slots.Count > 0;
        if (hasSlots)
        {
            if (!outerGrid.EntriesByKey.ContainsKey(panel))
            {
                outerGrid.AddEntry(panel, panel);
            }
            Fill(vehicle);
        }
        else
        {
            outerGrid.TryRemoveEntry(panel);
        }
        return hasSlots;
    }

    private void Fill(VehicleContainer vehicle)
    {
        grid.BeginAddingEntries();
        if (shownVehicle != vehicle.Parent.EntityID)
        {
            grid.Clear();
            shownVehicle = vehicle.Parent.EntityID;
        }
        int aboard = 0;
        EntityID? user = The.InGameUI.UIAllegiance.SharedKnowledge.GetInUseBy(vehicle.Parent.EntityID);
        List<SeatInfo> seats = Describe(vehicle, user);
        for (int i = 0; i < seats.Count; i++)
        {
            SeatInfo seat = seats[i];
            UpdateRow(i, seat);
            if (seat.Occupant != null)
            {
                aboard++;
            }
        }
        // Anyone carried without a seat must still be listed.
        List<Entity> unseated = new List<Entity>();
        vehicle.IterateContained(delegate(Entity e)
        {
            if (e.Intelligence != null && vehicle.GetEntityPlaceInVehicle(e) == null)
            {
                unseated.Add(e);
            }
        });
        foreach (Entity entity in unseated)
        {
            UpdateRow(entity.EntityID, new SeatInfo { Name = UWGame.Locale.Text("Aboard"), Tooltip = ComposeTooltip(UWGame.Locale.Text("Aboard"), UWGame.Locale.Text("Carried without a seat.")), Occupant = entity });
        }
        Grid.DeleteEntriesWithMixedKeyTypes(grid, (object key) => !(key is EntityID id) || unseated.Any((Entity e) => e.EntityID == id));
        grid.EndAddingEntries();
        panel.Summary = (aboard + unseated.Count).ToString();
    }

    private void UpdateRow(object key, SeatInfo seat)
    {
        GUIManager gui = The.InGameUI.gui;
        if (!grid.TryGetEntry(key, out var entry))
        {
            // The lighter box used by the grouped rows of the status categories.
            Grid box = (Grid)grid.AddGroup(key, hasBorder: true);
            box.TopMargin = 2;
            box.BottomMargin = 2;
            UIComponent row = new UIComponent(gui);
            row.Height = RowHeight;
            Label lblName = AddLabel(row, RowMargin, FirstLineY);
            lblName.ID = UIComponent.DataControlID.Caption;
            Label lblCargo = AddLabel(row, RowMargin, FirstLineY);
            lblCargo.ID = UIComponent.DataControlID.Stock;
            Label lblStatus = AddLabel(row, RowMargin, SecondLineY);
            lblStatus.ID = UIComponent.DataControlID.Value;
            box.AddEntry(key, row);
            entry = box;
        }
        Grid group = (Grid)entry;
        UIComponent content = group.Entries[0];
        string tooltip = seat.Tooltip;
        SetText((Label)content.FindChildById(UIComponent.DataControlID.Caption), seat.Name.ToUpper(), tooltip);
        Label cargoLabel = (Label)content.FindChildById(UIComponent.DataControlID.Stock);
        SetText(cargoLabel, seat.Cargo ?? "", tooltip);
        cargoLabel.X = group.Width - cargoLabel.Width - RowMargin;
        Label statusLabel = (Label)content.FindChildById(UIComponent.DataControlID.Value);
        SetText(statusLabel, (seat.Occupant == null) ? seat.Status : "", tooltip);
        content.ToolTip = tooltip;
        content.TooltipWidth = TooltipWidth;
        Entity linked = seat.Occupant ?? seat.Expected;
        Hyperlink link = content.Controls.OfType<Hyperlink>().FirstOrDefault();
        if (linked == null)
        {
            if (link != null)
            {
                content.Remove(link);
            }
            return;
        }
        if (link == null)
        {
            link = new Hyperlink(gui);
            link.Font = gui.ContentManager.Load<SpriteFont>(GUIManager.LCDandHUDBodyFontPath);
            content.Add(link);
        }
        // An expected entity's name follows the status text.
        int linkX = (seat.Occupant == null) ? RowMargin + statusLabel.Width + LinkGap : RowMargin;
        link.Position = new Point(linkX, SecondLineY);
        link.Text = linked.GetDisplayName();
        link.TargetEntityID = (uint)linked.EntityID;
    }

    private static Label AddLabel(UIComponent row, int x, int y)
    {
        Label label = new Label(The.InGameUI.gui);
        row.Add(label);
        label.Init(Label.LabelType.LCDNormal);
        label.Position = new Point(x, y);
        label.TooltipWidth = TooltipWidth;
        return label;
    }

    private static void SetText(Label label, string text, string tooltip)
    {
        if (label.Text != text)
        {
            label.Text = text;
            label.Width = label.TextWidth;
        }
        label.ToolTip = tooltip;
    }

    /// <summary>One entry per slot: driver, passenger, passenger/cargo, then cargo only.</summary>
    public static List<SeatInfo> Describe(VehicleContainer vehicle, EntityID? user = null)
    {
        // Not VehicleType: it defaults to Aircraft on types that never set it.
        bool flies = ((VehicleContainerType)vehicle.Parent.EntityType.ContainerType).Aircraft != null;
        // OrderBy is stable, so slots of one kind keep the vehicle type's order.
        List<PassengerOrCargoSlot> slots = vehicle.Slots.OrderBy((PassengerOrCargoSlot slot) => SlotRank(slot.PassengerOrCargoSlotType)).ToList();
        List<string> names = slots.Select((PassengerOrCargoSlot slot) => SlotName(slot.PassengerOrCargoSlotType, flies)).ToList();
        // NEW: pickup agreements reserve capacity before the boarding goals target individual seats.
        Dictionary<PassengerOrCargoSlot, Entity> pending = DescribePendingReservations(vehicle, user);
        List<SeatInfo> seats = new List<SeatInfo>();
        for (int i = 0; i < slots.Count; i++)
        {
            PassengerOrCargoSlot slot = slots[i];
            string name = names[i];
            if (names.Count((string n) => n == name) > 1)
            {
                name = name + " #" + names.Take(i + 1).Count((string n) => n == name);
            }
            float loaded = slot.CargoSlot?.BulkCarried ?? 0f;
            Entity expected = slot.DriversSlot?.TargetedBy ?? slot.PassengerSlot?.TargetedBy;
            bool provisional = expected == null && pending.TryGetValue(slot, out expected);
            string status = "-"; //// UWGame.Locale.Text("Empty");
            if (expected != null)
            {
                status = UWGame.Locale.Text("Reserved:");
            }
            else if (loaded > 0f)
            {
                status = UWGame.Locale.Text("Holding cargo");
            }
            else if (slot.CargoSlot?.TargetedByHauler != null)
            {
                expected = slot.CargoSlot.TargetedByHauler;
                status = UWGame.Locale.Text("Awaiting cargo: ");
            }
            CargoSlotType cargoType = slot.PassengerOrCargoSlotType.CargoSlotType;
            seats.Add(new SeatInfo
            {
                Name = name,
                Tooltip = SlotTooltip(name, slot.PassengerOrCargoSlotType, flies, provisional),
                Occupant = slot.DriversSlot?.Driver ?? slot.PassengerSlot?.Passenger,
                Expected = expected,
                Status = status,
                Cargo = (cargoType == null) ? null : string.Format("{0}/{1}", loaded.ToString("0.##", Config.Culture), cargoType.Capacity.ToString("0.##", Config.Culture))
            });
        }
        return seats;
    }

    private static Dictionary<PassengerOrCargoSlot, Entity> DescribePendingReservations(VehicleContainer vehicle, EntityID? user)
    {
        Dictionary<PassengerOrCargoSlot, Entity> pending = new Dictionary<PassengerOrCargoSlot, Entity>();

        Entity driver = vehicle.DrivenBy ?? Entity.FindByID(user);
        if (vehicle.DrivenBy == null && driver != null)
        {
            PassengerOrCargoSlot driverSeat = vehicle.GetFreeDriversSlot();
            if (driverSeat != null)
            {
                pending.Add(driverSeat, driver);
            }
        }

        PassengerPickupActivity pickup = PassengerPickupActivity.ForDriver(driver, vehicle.Parent.EntityID);
        if (pickup == null || pickup.HasEnded)
        {
            return pending;
        }

        // The actual seat is chosen on boarding; keep existing targets and predict the remaining places.
        List<PassengerOrCargoSlot> freeSeats = vehicle.Slots
            .Where(slot => slot.PassengerSlot != null && slot.PassengerSlot.Passenger == null
                && slot.PassengerSlot.TargetedBy == null && !pending.ContainsKey(slot)
                && (slot.DriversSlot == null || (slot.DriversSlot.Driver == null && slot.DriversSlot.TargetedBy == null))
                && (slot.CargoSlot == null || (slot.CargoSlot.BulkCarried == 0f && slot.CargoSlot.TargetedByHauler == null))
                && slot.PassengerOrCargoSlotType.PassengerSlotType.Comfort > 0f)
            .OrderByDescending(slot => slot.PassengerOrCargoSlotType.PassengerSlotType.Comfort)
            .ToList();
        foreach (Passenger passenger in pickup.PassengerItinerary)
        {
            Entity rider = passenger.Entity;
            if (rider == null || !pickup.IsPending(rider, vehicle)
                || vehicle.Slots.Any(slot => slot.PassengerSlot?.TargetedBy == rider))
            {
                continue;
            }
            if (freeSeats.Count == 0)
            {
                break;
            }
            pending.Add(freeSeats[0], rider);
            freeSeats.RemoveAt(0);
        }
        return pending;
    }

    private static int SlotRank(PassengerOrCargoSlotType type)
    {
        if (type.PassengerSlotType == null)
        {
            return 3;
        }
        if (type.PassengerSlotType.IsDriversSeat)
        {
            return 0;
        }
        return (type.CargoSlotType == null) ? 1 : 2;
    }

    private static string SlotName(PassengerOrCargoSlotType type, bool flies)
    {
        if (type.PassengerSlotType == null)
        {
            return UWGame.Locale.Text("Cargo hold");
        }
        if (type.PassengerSlotType.IsDriversSeat)
        {
            return flies ? UWGame.Locale.Text("Pilot seat") : UWGame.Locale.Text("Driver seat");
        }
        return (type.CargoSlotType == null) ? UWGame.Locale.Text("Passenger seat") : UWGame.Locale.Text("Passenger/cargo");
    }

    private static string SlotTooltip(string name, PassengerOrCargoSlotType type, bool flies, bool provisional)
    {
        List<string> sections = new List<string>();
        if (provisional)
        {
            sections.Add(UWGame.Locale.Text("Seat is chosen when boarding and may change."));
        }
        PassengerSlotType seat = type.PassengerSlotType;
        if (seat != null)
        {
            if (seat.IsDriversSeat)
            {
                sections.Add(flies ? UWGame.Locale.Text("Whoever sits here flies the aircraft.") : UWGame.Locale.Text("Whoever sits here drives the vehicle."));
            }
            else
            {
                if (type.CargoSlotType != null)
                {
                    sections.Add(UWGame.Locale.Text("Holds either a person or cargo, not both."));
                }
                else
                {
                    sections.Add(UWGame.Locale.Text("Can carry one passenger."));
                }
            }
            string comfort = Common.PercentageToString(seat.Comfort, includePlusPrefix: false, useColoring: true, Common.ValueTint.Neutral);
            sections.Add(string.Format(UWGame.Locale.Text("Comfort: {0}. (The most comfortable free passenger seat is taken first.)"), comfort));
        }

        if (type.CargoSlotType != null)
        {
            string capacity = Common.ValueToDecimalString(type.CargoSlotType.Capacity, useColoring: true, Common.ValueTint.Neutral);
            sections.Add(string.Format(UWGame.Locale.Text("Cargo capacity: {0} bulk."), capacity));
        }
        return ComposeTooltip(name, sections.ToArray());
    }

    /// <summary>A heading, then sections parted by dividers, as in the game's storage tooltips.</summary>
    private static string ComposeTooltip(string heading, params string[] sections)
    {
        StringBuilder text = new StringBuilder();
        Common.AppendHeaderOnLightBG(text, heading);
        for (int i = 0; i < sections.Length; i++)
        {
            if (i > 0)
            {
                // The space matters: TextArea only finds a line break at the start or end of a word.
                text.Append(" \n");
                Common.AppendDivider(text);
            }
            text.Append(sections[i]);
        }
        return text.ToString();
    }
}
