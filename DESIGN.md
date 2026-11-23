# Health Dashboard visual system

The [Tidewell reference](https://kombai.com/gallery/inspirations/dashboards-web-382/) informs the layout and visual hierarchy. The dashboard is a read-only workspace for reviewing synthetic health records.

- Shell: cool slate surround, white sidebar and top bar, and a pale gray-blue content canvas.
- Color: petrol blue (#0d5c72) for the lead card and interactive emphasis. Status dots keep their green, amber, or red colors and always have a text label.
- Type: system sans-serif with Chinese fallbacks. The page title is 28 px, section titles are 20 px, and summary values are 30 px with tabular digits.
- Layout: three summary cards, then four metric shortcuts beside a monthly exam-count chart, followed by the exam activity table. Individual clinical trends remain separate and use proportional time axes. On small screens the two-panel row stacks.


## Anatomy module

The embedded SVG uses an adult-proportion anterior view. The viewer's left is the body's right. The head, shoulder width, torso, pelvis, arms, and legs use a roughly 7.3:1 standing-height-to-head-height relationship. Lighter opacity indicates deeper structures in this composite view. The map is an index for navigating records.

Head, chest, and abdomen/pelvis are keyboard-accessible controls. Selecting a region changes the SVG viewBox for local zoom. Selecting an illustrated organ or a button in the detail panel opens the matching synthetic examination records.

Anatomical references consulted for the organ layout: OpenStax Anatomy and Physiology 2e, [lungs](https://openstax.org/books/anatomy-and-physiology-2e/pages/22-2-the-lungs), [heart](https://openstax.org/books/anatomy-and-physiology-2e/pages/19-1-heart-anatomy), [digestive accessory organs](https://openstax.org/books/anatomy-and-physiology-2e/pages/23-6-accessory-organs-in-digestion-the-liver-pancreas-and-gallbladder), and [kidneys](https://openstax.org/books/anatomy-and-physiology-2e/pages/25-3-gross-anatomy-of-the-kidney). The SVG simplifies shape and depth for navigation. It is an educational orientation graphic, not a diagnostic image. Clinical review is pending.

The Astra AI human-body reference contributes the viewer model rather than a copied asset. The anatomy panel now uses a large atlas viewport, region zoom, direct organ targets, a detail panel, and a persistent offline fallback. Its 3D-inspired viewer organization is adapted to the project's embedded SVG and synthetic records.
