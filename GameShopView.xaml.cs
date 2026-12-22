using System.Windows.Controls;

namespace JDProgress
{
    public partial class GameShopView : UserControl
    {
        public GameShopView()
        {
            InitializeComponent();
        }

        /// <summary>Starts each game's description at the top, however far the last one was scrolled.</summary>
        private void DescriptionChanged(object sender, System.Windows.Data.DataTransferEventArgs e)
        {
            DetailsScroll.ScrollToTop();
        }
    }
}
